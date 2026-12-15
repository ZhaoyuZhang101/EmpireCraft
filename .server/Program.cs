using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using EmpireCraft.Scripts;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.GeneralSystems.WorldMap;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.api;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json;
using UnityEngine;

namespace EmpireCraft.Server;

// 帝国盒子独立服务器的入口：没有窗口、没有画面，只算数据、开终端的端口，手机网页连上来玩。
//   EmpireCraftServer [--data 目录] [--state 目录] [--config 文件] [--port 8766] [--lang cz] [--scenario 剧本] [--frame 范围] [--size 0|1|2] [--speed 1] [--new]
//     --data      模组的数据目录(里头有 Terminal/index.html、Locales、WorldMaps 等)；不给就从程序所在处往上找
//     --state     本服务器自己存东西的目录(配置、账号、席位、上传的剧本、存档)；默认 ./state
//     --config    配置文件；默认 <存放目录>/server.json，头一回启动自动写一份(管理员账号密码、注册方式等在里头设)
//     --scenario  开局用的剧本：预设剧本的名字(如 ming_qing)，或自定剧本的文件夹(里头有 scenario.json)；不给就等管理员上传
//     --frame     地图范围 eurasia / oldworld / eastasia / westworld(剧本自己定了范围的照剧本)；--size 小中大
//     --speed     世界流速的倍数(1 = 五秒一月)
//     --new       丢开存档重新开局(原来的存档挪到 <存放目录>/saves-archive)。不加的话，有存档就接着存档里的世界跑，剧本只在没有存档时用来开局
//   存档在 <存放目录>/save：每隔几分钟自动存(配置文件 autosave_minutes)，退出时再存一次。
//   端口、语言、剧本、范围、大小、流速在配置文件里也能设，命令行给了的以命令行为准。
// 控制台命令：status 现状 · save 存档 · load 退回上次存档 · admin 管理员怎么进 · accounts 账号 · deluser <账号> 销号 · scenario <剧本> 重新开局 · reset 把眼下这个剧本重开一遍 ·
//             settings / set <项> <值> 模组设置 · laws / law <法则> on|off 世界法则 · miss 没实现的原版接口 · quit 退出
public static class Program
{
    private static volatile bool _stop;
    // 退出码：退出时存档没存成
    internal const int ExitSaveFailed = 5;
    private static ServerConfig _config;
    private static int _size = 1;
    // 存档：上回存(或读)是什么时候(进程启动起的秒数)、新开的局等世界就绪了先存一份、眼下这趟加载是不是读档
    private static readonly Stopwatch Uptime = Stopwatch.StartNew();
    private static double _lastSaveAt;
    private static bool _saveWhenReady, _resuming, _verify, _serial, _noBrowser, _noConsole;
    internal static volatile string LastSaveResult = "";
    // 换剧本时进程退出重来(见 StartScenario)：退出时不存档，systemd 拉起后照 pending_scenario.json 开局
    private static volatile bool _relaunch;
    private const string PendingFile = "pending_scenario.json";
    // 脱手(用户 2026-11-16 "本体不能全关掉吗")：模组拉起的核心接手以后，游戏本体整个关掉，只留核心跑；
    // 管理页点「停下核心，回到游戏」时存档、把游戏开回来、核心退出。_gameExe 是游戏 exe 的全路径(detach 时给的)
    private static volatile string _gameExe;
    private static volatile bool _returnToGame;
    private static double _returnAt = -1d;
    internal static bool Detached => _gameExe != null;
    // 从面板、托盘停下核心(没脱手、本机有核心窗口时)：同回到游戏一样等一秒再照常退出，只是不开游戏
    private static volatile bool _stopSoon;
    // 数据目录(带 Terminal/ 与 Locales/)：核心窗口取图标、看有没有主机面板网页
    internal static string DataRoot;
    private static double _statusAt;

    public static int Main(string[] args)
    {
        // 没有控制台时设置输出编码会抛"句柄无效"：政体编辑器把核心当后台进程拉起、不给它控制台，
        // 以前核心在这一行就退了(退出码 3762504530，2026-11-16 用户截图"核心刚起来就退了")。接住，照常往下走
        try
        {
            Console.OutputEncoding = new UTF8Encoding(false);
        }
        catch (Exception)
        {
            // 没有控制台：输出稍后改写进 core.log(见 HideConsole)
        }
        // 模组里 async 的接续与没接住的异常排回主循环(同 Unity)，不让它们在线程池里把进程带走
        SynchronizationContext.SetSynchronizationContext(new MainThreadContext());
        string data = null, state = null, configPath = null, lang = null, scenario = null, frameId = null;
        int? port = null, size = null;
        float? speed = null;
        float runSeconds = 0f;
        bool bootOnly = false, fresh = false, profile = false, realtime = false, tryDecrees = false, forceDecrees = false;
        for (int i = 0; i < args.Length; i++)
        {
            string next = i + 1 < args.Length ? args[i + 1] : null;
            switch (args[i])
            {
                case "--data":
                    data = next;
                    i++;
                    break;
                case "--state":
                    state = next;
                    i++;
                    break;
                case "--config":
                    configPath = next;
                    i++;
                    break;
                case "--port":
                    if (int.TryParse(next, out int givenPort)) port = givenPort;
                    i++;
                    break;
                case "--lang":
                    lang = next;
                    i++;
                    break;
                case "--scenario":
                    scenario = next;
                    i++;
                    break;
                case "--frame":
                    frameId = next;
                    i++;
                    break;
                case "--size":
                    if (int.TryParse(next, out int givenSize)) size = givenSize;
                    i++;
                    break;
                case "--speed":
                    if (float.TryParse(next, NumberStyles.Float, CultureInfo.InvariantCulture, out float givenSpeed)) speed = givenSpeed;
                    i++;
                    break;
                case "--quiet":
                    LogService.Quiet = true;
                    break;
                case "--new":
                    fresh = true;
                    break;
                case "--no-console":
                    // 收起自己的命令行窗口、输出写进 core.log(见 HideConsole；要等存放目录定了才收)
                    _noConsole = true;
                    break;
                case "--no-browser":
                    // 有桌面也不自动亮出核心窗口(托盘图标照有)、不自动开管理页(见 Announce)
                    _noBrowser = true;
                    break;
                case "--profile":
                    // 排查用：打开模组自带的分段计时，每十秒报一次各段平均每步耗时
                    profile = true;
                    break;
                case "--verify-fronts":
                    // 排查用：军团战线的陆上战线段多核算完，再照原样逐国算一遍逐城逐块比(见 FrontSystem.Parallel)，收尾时报对不上的份数
                    FrontSystem.VerifyParallelSectors = true;
                    break;
                case "--front-background":
                    // 排查用：战线段照游戏里那样在后台算、不等(见 FrontSystem.Parallel)；配 --verify-fronts 在交给后台的当场照原样算一份来比
                    FrontSystem.ForceBackground = true;
                    break;
                case "--verify-wild":
                    // 排查用：无人区挂法理、认领按事件只改受影响的地块，每核先照整片算一遍再逐块比(见 WildernessSystem.Verified)，收尾时报对不上的块数
                    WildernessSystem.VerifyIncremental = true;
                    break;
                case "--no-stretch":
                    // 对照用：算不过来也不把城市经济攒月份结(见 TuneStretch)
                    _stretchOff = true;
                    break;
                case "--verify-caches":
                    // 排查用：几处一帧一算的缓存每回都照老办法现算来比(见 CacheAudit)，收尾时报
                    EmpireCraft.Scripts.HelperFunc.CacheAudit.Enabled = true;
                    break;
                case "--verify-save":
                    // 排查用：模组存档多核写完，再照老办法一个核写一份逐字节比(见 ParallelSaveWriter)，收尾时报
                    EmpireCraft.Scripts.Data.ParallelSaveWriter.Verify = true;
                    break;
                case "--verify-scope":
                    // 排查用：就近动员按敌国名单找出的敌方，再照老办法逐个问一遍核对，收尾时报对不上的次数
                    WarScopeSystem.VerifyHostiles = true;
                    break;
                case "--serial":
                    // 排查用：不用多核(同游戏里一样逐国算)，对比快慢
                    ParallelWork.MaxWorkers = 1;
                    FrontSystem.ParallelSectors = false;
                    _serial = true;
                    break;
                case "--verify":
                    // 排查用：读档读完当场把世界核心再写一份到 <存放目录>/save.verify，同存档里的 world.json 比(应当一字不差)
                    _verify = true;
                    break;
                case "--verbose":
                    Shim.Verbose = true;
                    break;
                case "--trace":
                    Trace();
                    break;
                case "--boot-only":
                    // 排查用：初始化(给了剧本就连开局)走完，报账退出
                    bootOnly = true;
                    break;
                case "--run":
                    // 排查用：开局后照常跑这么多秒，然后报账退出
                    float.TryParse(next, NumberStyles.Float, CultureInfo.InvariantCulture, out runSeconds);
                    bootOnly = true;
                    i++;
                    break;
                case "--try-decrees":
                    // 排查用：同 --run 一起给，开跑前替各国君主把大政(迁都、设陪京、改制，见 RulerDecrees)过一遍天平，
                    // 每样找头一位办得成的君主发起，收尾时报办成了没有
                    tryDecrees = true;
                    if (next == "force")
                    {
                        forceDecrees = true;
                        i++;
                    }
                    break;
                case "--realtime":
                    // 排查用：同 --run 一起给，照正式运行那样按现实时钟走(一圈分几步、算不过来就慢下来)，收尾时报实际流速
                    realtime = true;
                    break;
                case "--help" or "-h":
                    Console.WriteLine("EmpireCraftServer [--data dir] [--state dir] [--config file] [--port 8766] [--lang cz|ch|en] [--scenario name|dir] [--frame id] [--size 0|1|2] [--speed 1] [--new] [--quiet] [--no-browser] [--no-console]");
                    return 0;
            }
        }
        data = data != null ? Path.GetFullPath(data) : FindData();
        if (data == null || !File.Exists(Path.Combine(data, "Terminal", "index.html")))
        {
            Console.Error.WriteLine("找不到数据目录(要有 Terminal/index.html)。用 --data 指明。");
            return 2;
        }
        DataRoot = data;
        state = Path.GetFullPath(state ?? "state");
        Directory.CreateDirectory(state);
        WorldSave.Root = state;
        if (_noConsole) HideConsole();
        _config = ServerConfig.Load(configPath != null ? Path.GetFullPath(configPath) : Path.Combine(state, "server.json"));
        lang ??= _config.lang;
        scenario ??= string.IsNullOrWhiteSpace(_config.scenario) ? null : _config.scenario;
        frameId ??= string.IsNullOrWhiteSpace(_config.frame) ? null : _config.frame;
        _size = size ?? _config.size;
        // 上一个进程换剧本时退出前记下的：这回就按它重新开局
        string pendingPath = Path.Combine(state, PendingFile);
        if (File.Exists(pendingPath))
        {
            try
            {
                var pending = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(pendingPath));
                scenario = (string)pending["scenario"] ?? scenario;
                frameId = (string)pending["frame"] ?? frameId;
                _size = (int?)pending["size"] ?? _size;
                fresh = true;
                Console.WriteLine("  换剧本后重启：开局 " + scenario);
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("  换剧本的记录读不出来，照常启动: " + exception.Message);
            }
            try { File.Delete(pendingPath); } catch (Exception) { }
        }
        float baseSpeed = Math.Max(0.01f, speed ?? _config.speed);
        // 后台模拟(人口、财政、稳定……)每一步能用的时间：服务器不画图，给得比游戏宽，世界走得快就再放宽
        // (游戏里是一帧剩下的 1~4 毫秒；照那么给，流速一高月度结算就排不上，城里收不上税、国库见底)
        SimulationFrameBudget.ServerMilliseconds = Math.Clamp(12d * baseSpeed, 12d, 250d);
        // 纯数据：多核算的几处(见 ParallelWork)用上全部的核
        if (!_serial) ParallelWork.MaxWorkers = Environment.ProcessorCount;
        // 存档时模组那份数据分给几个核同时写(见 ParallelSaveWriter)
        EmpireCraft.Scripts.Data.ParallelSaveWriter.Enabled = !_serial;
        EmpireCraft.Scripts.Data.ParallelSaveWriter.SelfChecked = true;

        LM.Language = lang;
        LM.LoadJson("en", Path.Combine(data, "Locales", "en.json"));
        if (lang != "en") LM.LoadJson(lang, Path.Combine(data, "Locales", lang + ".json"));
        // 文字表读不到的话，满屏都是键名(city_suffix_county 之类)：一上来就说清楚
        if (LM.Count(lang) == 0)
            Console.Error.WriteLine("[error] 文字表没读到：" + Path.Combine(data, "Locales", lang + ".json") + " 不存在或读不出来。数据目录要带上整个 Locales 文件夹，语言写 cz(简体)、ch(繁体)或 en。");
        Application.persistentDataPath = state;
        ModClass._declare = new ModDeclare { FolderPath = data, UID = "EmpireCraft" };
        PlayerConfig.dict["language"] = new PlayerOptionData { stringVal = lang };
        // 手机网页照这个定用哪种文字
        LocalizedTextManager.instance = new LocalizedTextManager { language = lang };
        Console.WriteLine("帝国盒子独立服务器");
        Console.WriteLine("  数据: " + data);
        Console.WriteLine("  存放: " + state);
        Console.WriteLine("  配置: " + _config.Path);

        var world = new MapBox();
        World.world = world;
        ModClass mod = Boot();
        // 服务器里没有小人和建筑的实体，只能按"纯净地图"的口径算(人物建筑都是数据)：设置里写了什么都照这个来
        ModClass.PURE_MAP_MODE = true;
        if (profile) FrameProfiler.SetEnabled(true);
        // 模组每帧的那一趟(战线、人口、终端主机……)：游戏里是 Unity 每帧调的，这里由主循环调
        var modUpdate = (Action)Delegate.CreateDelegate(typeof(Action), mod, typeof(ModClass).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic));

        // 独立服务器自己的那一层：玩家账号、管理员登入、上传剧本
        ServerRoutes.Config = _config;
        ServerRoutes.Accounts.Load(Path.Combine(state, "accounts.json"));
        ServerRoutes.StartScenario = (name, frame, givenSize) => StartScenario(name, frame ?? frameId, givenSize ?? _size);
        // 手机等待页的进度条：开局、读档时报剧本名、做到第几成、用了几秒(见 TerminalHost.LoadingProgress)
        TerminalHost.LoadingProgress = () =>
        {
            bool loading = SmoothLoader.isLoading() || ServerRoutes.ScenarioState == "loading";
            if (!loading) return null;
            int total = SmoothLoader.Total, done = SmoothLoader.Done;
            int pct = total > 0 ? Math.Min(99, done * 100 / total) : 0;
            return new Newtonsoft.Json.Linq.JObject
            {
                ["name"] = DisplayName(ServerRoutes.ScenarioName ?? ""), ["pct"] = pct,
                ["secs"] = LoadClock.IsRunning ? (int)LoadClock.Elapsed.TotalSeconds : 0
            };
        };
        ServerRoutes.DefaultSize = _size;
        // 剧本表、地图范围先读好：管理员在手机上挑剧本时(网络线程)只读不写
        if (!WorldMapData.EnsureLoaded() || !EarthTerrain.EnsureLoaded())
            Console.Error.WriteLine("[error] 世界地图的数据读不出来(数据目录里要有 WorldMaps)：按剧本开不了局。");
        TerminalHost.ServerRoutes = ServerRoutes.Handle;
        TerminalServer.MaxBody = 24 * 1024 * 1024;
        TerminalServer.CrossOrigin = true;
        // 席位跟着账号走、注册不设上限；上限管的是同时在线的人数
        TerminalPairing.ConcurrentMode = true;
        TerminalPairing.Limit = _config.max_seats;
        // 联机大厅：照配置文件里写的接(这几样也是模组设置，管理员在手机上的「设置」里同样能改)
        if (!string.IsNullOrWhiteSpace(_config.lobby) && ModClass.modConfig != null)
        {
            string lobby = _config.lobby.Trim();
            bool line = lobby is "global" or "china";
            ModClass.modConfig.Set("Terminal_Lobby_Line_Text", line ? lobby : "global");
            ModClass.modConfig.Set("Terminal_Lobby_Url_Text", line ? "" : lobby);
            ModClass.modConfig.Set("Terminal_Room_Name_Text", _config.room_name ?? "");
            ModClass.modConfig.Set("terminal_room_open_toggle", _config.room_open ? "true" : "false");
            ModClass.modConfig.Set("terminal_lobby_toggle", "true");
        }

        // 有存档就接着存档里的世界跑；没有(或加了 --new)才按剧本开局
        bool resumed = false;
        if (!fresh && WorldSave.Exists)
        {
            resumed = Resume();
            if (!resumed) Console.Error.WriteLine("  主档、备份都读不出来(读不出来的主档挪到了 save.bad 留查，备份没动)" + (scenario != null ? "；改按剧本开局" : ""));
        }
        if (!resumed && scenario != null && !StartScenario(scenario, frameId, _size)) return 3;
        if (bootOnly)
        {
            for (int guard = 0; guard < 200000 && SmoothLoader.isLoading(); guard++) Step(world, modUpdate, 0.02f);
            if (runSeconds > 0f)
            {
                int frames = 0, failures = 0;
                var timer = Stopwatch.StartNew();
                if (forceDecrees) DecreeProbe.Force(world);
                if (tryDecrees) DecreeProbe.Launch(world);
                double startedWorld = world.getCurWorldTime(), lastReal = 0d, slowest = 0d;
                int tallied = int.MinValue;
                while (timer.Elapsed.TotalSeconds < runSeconds)
                {
                    float tick = 0.02f;
                    if (realtime)
                    {
                        double nowReal = timer.Elapsed.TotalSeconds;
                        tick = (float)(nowReal - lastReal);
                        slowest = Math.Max(slowest, tick);
                        lastReal = nowReal;
                    }
                    Time.unscaledDeltaTime = Time.deltaTime = tick;
                    Time.unscaledTime = Time.time += tick;
                    Time.frameCount++;
                    try
                    {
                        if (realtime)
                        {
                            float walked = Round(world, modUpdate, Math.Min(tick, MaxRoundSeconds) * baseSpeed);
                            // 同正式运行一样报实际流速、按它调城市经济攒几个月结(见 Pace、TuneStretch)
                            Pace(walked, tick, baseSpeed, world);
                            if (_lagging) Thread.Yield();
                            else Thread.Sleep(1);
                        }
                        else Step(world, modUpdate, 0.02f * baseSpeed);
                        // 每十年记一行天下分合的账
                        int decade = Date.getCurrentYear() / 10;
                        if (decade != tallied && Config.game_loaded && world.cities.Count > 0)
                        {
                            tallied = decade;
                            Console.WriteLine("  " + WorldSave.Tally());
                        }
                    }
                    catch (Exception exception)
                    {
                        if (failures++ < 3) Console.Error.WriteLine("[error] 主循环: " + exception);
                    }
                    frames++;
                }
                if (realtime)
                    Console.WriteLine("  按现实时钟：设定流速 " + (baseSpeed * 100f).ToString("0") + "%，实际 " +
                                      ((world.getCurWorldTime() - startedWorld) / timer.Elapsed.TotalSeconds * 100d).ToString("0") + "%，共 " + Slices + " 步，最慢的一圈 " +
                                      (slowest * 1000d).ToString("0") + " 毫秒");
                if (tryDecrees) DecreeProbe.Report();
                if (WarScopeSystem.VerifyHostiles)
                    Console.WriteLine("  就近动员核对 " + WarScopeSystem.HostileChecks + " 国次，对不上 " + WarScopeSystem.HostileMismatches + " 次");
                Console.WriteLine("  无人区按事件改：挂法理 " + WildernessSystem.AttachIncrementalRuns + " 次，认领按事件 " + WildernessSystem.ClaimIncrementalRuns +
                                  " 次、整片 " + WildernessSystem.ClaimWholeRuns + " 次" +
                                  (WildernessSystem.VerifyIncremental ? "；对拍 " + WildernessSystem.VerifyRuns + " 次，对不上 " + WildernessSystem.VerifyMismatches +
                                                                        " 块，整片合计 " + WildernessSystem.VerifyWholeMs.ToString("0") + " 毫秒、按事件合计 " +
                                                                        WildernessSystem.VerifyIncrementalMs.ToString("0") + " 毫秒" : ""));
                if (profile) PrintLedger(world.getCurWorldTime() - startedWorld);
                Console.WriteLine("  " + WorldSave.Tally());
                Console.WriteLine("  " + WarManager.ShimEndingsLine());
                Console.WriteLine("  跑了 " + frames + " 步(出错 " + failures + " 步)，到 " + Date.getCurrentYear() + " 年 " + Date.getCurrentMonth() + " 月：" + world.kingdoms.Count + " 国，" +
                                  world.cities.Count + " 城，" + world.units.Count + " 人，" + world.wars.Count + " 场战事");
                Console.WriteLine("  战线段多核：" + FrontSystem.ParallelBatches + " 批、" + FrontSystem.ParallelSides + " 份(用 " + ParallelWork.MaxWorkers + " 个线程)" +
                                  (FrontSystem.ForceBackground ? "；后台 " + FrontSystem.BackgroundSides + " 份、没等到 " + FrontSystem.BackgroundMissed + " 次、外交变了重来 " +
                                                                 FrontSystem.BackgroundDrops + " 次、取用时剔掉 " + FrontSystem.RefreshedZones + " 块" : "") +
                                  "；地形层一轮 " + FrontSystem.LayerZones + " 块、" + FrontSystem.LayerFrames + " 帧、" + FrontSystem.LayerMilliseconds.ToString("0") + " 毫秒" +
                                  (FrontSystem.VerifyParallelSectors ? "；核对 " + FrontSystem.VerifiedSides + " 份，对不上 " + FrontSystem.VerifyMismatches + " 份" +
                                                                        "；敌友表捷径核对 " + FrontSystem.RelationChecks + " 格，对不上 " + FrontSystem.RelationMismatches + " 格" : ""));
                var ages = world.units.getSimpleList().Where(unit => unit?.data != null && unit.isAlive() && unit.isSapient()).Select(unit => unit.getAge()).ToList();
                Console.WriteLine("  在世的人 " + ages.Count + "，最老 " + (ages.Count > 0 ? ages.Max() : 0) + " 岁，过百岁 " + ages.Count(age => age >= 100) + " 人");
                Console.WriteLine("  " + EmpireCraft.Scripts.GeneralSystems.Decisions.DecisionSystem.Summary() + "；过秤 " + EmpireCraft.Scripts.GeneralSystems.Decisions.DecisionSystem.Planned + " 人次、有候选 " + EmpireCraft.Scripts.GeneralSystems.Decisions.DecisionSystem.Weighed);
            }
            if (world.cities.Count > 0 && Config.game_loaded)
            {
                Console.WriteLine("  存前: " + WorldSave.Digest());
                SaveNow("收尾");
            }
            if (EmpireCraft.Scripts.HelperFunc.CacheAudit.Enabled)
                Console.WriteLine("  " + EmpireCraft.Scripts.HelperFunc.CacheAudit.Report());
            Console.WriteLine("  模组存档：多核写 " + EmpireCraft.Scripts.Data.ParallelSaveWriter.Written + " 回(上回 " +
                              EmpireCraft.Scripts.Data.ParallelSaveWriter.LastMilliseconds.ToString("0") + " 毫秒)，退回一个核 " +
                              EmpireCraft.Scripts.Data.ParallelSaveWriter.FellBack + " 回" +
                              (EmpireCraft.Scripts.Data.ParallelSaveWriter.Verify
                                  ? "；核对 " + EmpireCraft.Scripts.Data.ParallelSaveWriter.Verified + " 回一字不差，对不上 " + EmpireCraft.Scripts.Data.ParallelSaveWriter.Mismatched + " 回"
                                  : ""));
            Console.WriteLine("还没实现的原版接口 " + Shim.MissingKinds + " 种，调用最多的：");
            Console.Write(Shim.Report(80));
            return 0;
        }

        TerminalHost.Port = port ?? _config.port;
        TerminalHost.Enabled = true;
        Console.CancelKeyPress += (_, cancel) =>
        {
            cancel.Cancel = true;
            _stop = true;
        };
        // 被系统停掉(systemctl stop、kill)：也照常收尾存档
        IDisposable terminated = null;
        try
        {
            terminated = global::System.Runtime.InteropServices.PosixSignalRegistration.Create(global::System.Runtime.InteropServices.PosixSignal.SIGTERM, signal =>
            {
                signal.Cancel = true;
                _stop = true;
            });
        }
        catch (Exception)
        {
            // 这个系统上收不到这种信号：只靠 quit 和 Ctrl+C
        }
        new Thread(ReadConsole) { IsBackground = true, Name = "console" }.Start();

        var clock = Stopwatch.StartNew();
        double last = 0;
        bool announced = false;
        int failed = 0;
        while (!_stop)
        {
            double now = clock.Elapsed.TotalSeconds;
            float delta = (float)(now - last);
            last = now;
            Time.unscaledDeltaTime = Time.deltaTime = Time.smoothDeltaTime = delta;
            Time.unscaledTime = Time.time = (float)now;
            Time.frameCount++;
            long roundStarted = Stopwatch.GetTimestamp();
            bool behind = false;
            try
            {
                float owed = Math.Min(delta, MaxRoundSeconds) * baseSpeed;
                float walked = Round(world, modUpdate, owed);
                behind = delta > MaxRoundSeconds || walked < owed * Math.Max(0.01f, TerminalHost.SpeedFactor) * 0.999f;
                Pace(walked, delta, baseSpeed, world);
            }
            catch (Exception exception)
            {
                if (failed++ < 20) Console.Error.WriteLine("[error] 主循环: " + exception);
            }
            // 端口开不了，或只在本机开得了、外头连不进来(多半被别的程序占着)：明说并退出，不装作起来了
            string portError = TerminalHost.Running ? (TerminalHost.Lan ? null : "只在本机(127.0.0.1)开得了，别的机器连不进来") : TerminalHost.PortError;
            if (!announced && TerminalHost.Running && portError == null)
            {
                announced = true;
                Announce();
            }
            if (!announced && portError != null)
            {
                Console.Error.WriteLine("[error] " + TerminalHost.Port + " 端口开不了: " + portError);
                Console.Error.WriteLine("        多半是被别的程序占着(同一台机器上的联机大厅默认用 8765)。在配置文件 " + _config.Path + " 里把 port 换一个，或启动时加 --port。");
                return 4;
            }
            bool ready = Config.game_loaded && !SmoothLoader.isLoading() && world.cities.Count > 0;
            // 读档读回来的"席位 → 君主"：终端主机把席位载入了、世界也读完了才交还
            if (WorldSave.PendingSeats != null && TerminalHost.Running && ready)
            {
                int restored = TerminalHost.RestoreSeatRulers(WorldSave.PendingSeats);
                WorldSave.PendingSeats = null;
                if (restored > 0) Console.WriteLine("  " + restored + " 个席位接着领原来的君主");
            }
            if (ready && _config.autosave_minutes > 0 && Uptime.Elapsed.TotalSeconds - _lastSaveAt >= _config.autosave_minutes * 60d) SaveNow("自动");
            // 回到游戏：等一秒让管理页那次请求的回话发出去，再照常退出(退出时存档、开游戏)
            if (CoreShell.Active && Uptime.Elapsed.TotalSeconds - _statusAt >= 2d)
            {
                _statusAt = Uptime.Elapsed.TotalSeconds;
                CoreShell.Status = ShellStatus(world);
            }
            if ((_returnToGame || _stopSoon) && _returnAt < 0) _returnAt = Uptime.Elapsed.TotalSeconds + 1d;
            if (_returnAt >= 0 && Uptime.Elapsed.TotalSeconds >= _returnAt) _stop = true;
            // 算得过来就歇到二十毫秒一圈；算不过来(世界走得比设定的慢)只让一让别的线程
            int spent = (int)Stopwatch.GetElapsedTime(roundStarted).TotalMilliseconds;
            // (算不过来时不睡：Windows 上睡一毫秒实际要等到下一个时钟滴答，十几毫秒，一圈白丢百分之几)
            if (behind) Thread.Yield();
            else Thread.Sleep(Math.Max(1, 20 - spent));
        }
        terminated?.Dispose();
        if (_relaunch)
        {
            TerminalHost.Enabled = false;
            TerminalHost.Tick();
            Console.WriteLine("换剧本：进程退出，由系统重新拉起后开局。");
            return 0;
        }
        // 退出时存档没存成：说清楚，并以 ExitSaveFailed 退出——更新脚本据此不换版本(见 Tools/StandaloneServer/install.sh)，
        // 以前不看结果、照样报正常退出，脚本接着换版本，重启后接上的是更早的进度
        bool saveFailed = Config.game_loaded && !SmoothLoader.isLoading() && world.cities.Count > 0 && !SaveNow("退出");
        TerminalHost.Enabled = false;
        TerminalHost.Tick();
        // 存完档、端口关了再开游戏：游戏起来后见核心端口不通，就读回这份存档
        if (_returnToGame) LaunchGame();
        CoreShell.Stop();
        if (saveFailed) Console.Error.WriteLine("[error] 退出时存档没存成，下回启动接着的是上一份存档。");
        Console.WriteLine("已停。");
        Console.Out.Flush();
        return saveFailed ? ExitSaveFailed : 0;
    }

    // 标准输入 detach <游戏exe全路径>：记下路径，回"已脱手"。之后游戏退出，标准输入读到头、标准输出与错误的管道断开，
    // 再往控制台写就出错，所以回完话把输出改写到存放目录的 core.log(往后核心的一切说明都在那里)
    private static void Detach(string exe)
    {
        exe = exe.Trim().Trim('"');
        if (exe.Length == 0)
        {
            Console.WriteLine("用法：detach <游戏 exe 的全路径>");
            return;
        }
        _gameExe = exe;
        Console.WriteLine("已脱手：游戏关掉后核心照常跑，管理页可「停下核心，回到游戏」(" + exe + ")");
        try
        {
            Console.Out.Flush();
            Console.Error.Flush();
        }
        catch (Exception)
        {
            // 管道已经断了也不要紧
        }
        LogToFile("脱手，游戏 " + exe);
        // 游戏关了以后，核心在这台电脑上要看得见：起核心窗口(面板)和托盘图标，窗口亮出来
        CoreShell.Start(show: true);
    }

    // 往后的输出都写进存放目录的 core.log(脱手后控制台的管道会断；--no-console 时没有控制台)
    private static void LogToFile(string why)
    {
        try
        {
            var log = new StreamWriter(new FileStream(Path.Combine(WorldSave.Root, "core.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
                new UTF8Encoding(false)) { AutoFlush = true };
            TextWriter writer = TextWriter.Synchronized(log);
            Console.SetOut(writer);
            Console.SetError(writer);
            Console.WriteLine("── " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + why);
        }
        catch (Exception)
        {
            Console.SetOut(TextWriter.Null);
            Console.SetError(TextWriter.Null);
        }
    }

    // --no-console(政体编辑器、桌面快捷方式拉起的核心)：核心是控制台程序，双击会多一个黑色命令行窗口；收起它，界面只留核心自己的窗口和托盘
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern IntPtr GetConsoleWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);

    private static void HideConsole()
    {
        if (!OperatingSystem.IsWindows()) return;
        LogToFile("不带控制台启动");
        try
        {
            IntPtr console = GetConsoleWindow();
            if (console != IntPtr.Zero) ShowWindow(console, 0);
        }
        catch (Exception)
        {
            // 没有控制台(本来就是隐藏着拉起的)
        }
    }

    // 管理页、面板、托盘上的「停下核心」(见 ServerRoutes /api/admin/return)：主循环一秒后照常退出(退出时存档)。
    // 脱手的还要把游戏开回来；没脱手的只在本机有核心窗口时许停(服务器上常驻的不许从网页停，systemd 也会马上拉起来)
    internal static bool CanStop => Detached || CoreShell.Active;

    // 托盘「退出核心」：存档退出，脱手的也不开回游戏(游戏下回自己开起来时照常把这一局带回去，见模组 CoreHost)
    internal static bool RequestQuit()
    {
        if (!CoreShell.Active) return false;
        _stopSoon = true;
        return true;
    }

    internal static bool RequestReturn()
    {
        if (Detached) _returnToGame = true;
        else if (CoreShell.Active) _stopSoon = true;
        else return false;
        return true;
    }

    // 开回游戏：本机已有同名进程在跑(用户自己又开了)就不开第二个。工作目录取 exe 所在目录；
    // 核心是游戏拉起来的，Steam 给的环境变量都继承着，直接启动就行
    private static void LaunchGame()
    {
        string exe = _gameExe;
        if (string.IsNullOrEmpty(exe)) return;
        try
        {
            string name = Path.GetFileNameWithoutExtension(exe);
            Process[] running = Process.GetProcessesByName(name);
            bool already = running.Length > 0;
            foreach (Process process in running) process.Dispose();
            if (already)
            {
                Console.WriteLine("游戏已经开着(" + name + ")，不再开第二个");
                return;
            }
            if (!File.Exists(exe))
            {
                Console.Error.WriteLine("[error] 游戏 exe 不在了，没开回游戏: " + exe);
                return;
            }
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" })?.Dispose();
            Console.WriteLine("已开回游戏: " + exe);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("[error] 开回游戏失败: " + exception.Message);
        }
    }

    // 开服后在命令行说清楚：手机打开哪个地址、管理员怎么进、玩家怎么注册
    private static void Announce()
    {
        Console.WriteLine("  ─────────────────────────────");
        Console.WriteLine("  手机打开: http://" + TerminalHost.PrimaryAddress());
        AnnounceAdmin();
        Console.WriteLine("  玩家注册: " + (_config.registration switch
        {
            "closed" => "已关闭(配置文件 registration)",
            "code" => "凭邀请码 " + _config.invite_code,
            _ => "开放"
        }) + "；已有账号 " + ServerRoutes.Accounts.Count + " 个");
        if (TerminalHost.LobbyEnabled) Console.WriteLine("  联机大厅: " + TerminalHost.LobbySocket + (TerminalHost.RoomOpen ? "（公开）" : "（不公开）") + "，接上没有用 status 看");
        if (World.world.cities.Count == 0 && !SmoothLoader.isLoading()) Console.WriteLine("  还没有世界：用管理员账号登进手机网页挑一个剧本载入(也可以用剧本编辑器「发到服务器」，或启动时加 --scenario)");
        Console.WriteLine("  ─────────────────────────────");
        // Windows 上有桌面、直接运行的：起核心自己的窗口(面板)和托盘图标；别的系统照旧在浏览器里开管理页
        if (OperatingSystem.IsWindows())
        {
            if (!LogService.Quiet && HasDesktop()) CoreShell.Start(show: !_noBrowser);
        }
        else OpenAdminPage();
    }

    // 主机面板的地址(核心窗口里嵌的那页)：有 Terminal/host.html 就开它，没有开终端首页；带 #admin= 码或票，面板自己登入管理员
    internal static string PanelLink()
    {
        string page = DataRoot != null && File.Exists(Path.Combine(DataRoot, "Terminal", "host.html")) ? "host.html" : "";
        return "http://127.0.0.1:" + TerminalHost.Port + "/" + page + "#admin=" + (_config.AdminByPassword ? ServerRoutes.IssueAdminTicket() : TerminalHost.AdminCode);
    }

    // 托盘提示上的一行状态(主线程上拼)
    private static string ShellStatus(MapBox world)
    {
        string text = "帝国盒子核心 · ";
        if (SmoothLoader.isLoading()) text += "正在开局";
        else if (world.cities.Count == 0) text += "还没有世界";
        else text += "第 " + Date.getCurrentYear() + " 年 " + Date.getCurrentMonth() + " 月";
        text += " · 手机在线 " + TerminalHost.OnlineSeats() + " 部";
        if (Detached) text += " · 游戏已关";
        return text;
    }

    // 核心的界面就是终端网页的管理员那一页(用户 2026-11-16 "支持gui的服务器可以考虑给核心一个gui或者就直接打开管理员账号""网页版gui")：
    // 在有桌面的机器上直接跑(双击、桌面上手动开)的，端口一通就在本机浏览器里打开一回，地址带 #admin=管理员码，网页自己登入管理员。
    // 不开的：--quiet(模组拉起的核心，模组那头自己开，见 CoreHost)、systemd 常驻、经 SSH 登进去跑的、没有桌面的、--no-browser。
    // 配了账号密码的带一张一次性票(见 ServerRoutes.IssueAdminTicket)，同样免登
    private static void OpenAdminPage()
    {
        if (_noBrowser || LogService.Quiet || !HasDesktop()) return;
        string url = AdminLink();
        try
        {
            ProcessStartInfo start = OperatingSystem.IsWindows() ? new ProcessStartInfo(url) { UseShellExecute = true }
                : OperatingSystem.IsMacOS() ? new ProcessStartInfo("open", url)
                : new ProcessStartInfo("xdg-open", url);
            Process.Start(start)?.Dispose();
            Console.WriteLine("  已在本机浏览器打开管理页(不想自动打开就加 --no-browser)");
        }
        catch (Exception exception)
        {
            Console.WriteLine("  本机浏览器打不开(" + exception.Message + ")：自己打开 http://127.0.0.1:" + TerminalHost.Port + "/ 用管理员码登入");
        }
    }

    // 本机以管理员身份打开的地址：凭码的带管理员码，配了账号密码的当场发一张一次性票(120 秒内兑一回)
    internal static string AdminLink() =>
        "http://127.0.0.1:" + TerminalHost.Port + "/#admin=" + (_config.AdminByPassword ? ServerRoutes.IssueAdminTicket() : TerminalHost.AdminCode);

    private static bool HasDesktop()
    {
        static bool Set(string name) => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name));
        if (Set("INVOCATION_ID") || Set("EMPIRECRAFT_RELAUNCH") || Set("SSH_CONNECTION") || Set("SSH_TTY")) return false;
        if (OperatingSystem.IsWindows()) return Environment.UserInteractive;
        if (OperatingSystem.IsMacOS()) return true;
        return Set("DISPLAY") || Set("WAYLAND_DISPLAY");
    }

    private static void AnnounceAdmin()
    {
        if (_config.AdminByPassword) Console.WriteLine("  管理员: 账号 " + (_config.admin_user ?? "") + "，密码见配置文件(admin_password)");
        else Console.WriteLine("  管理员码: " + TerminalHost.AdminCode + "    (在配置文件里设 admin_user、admin_password 后改用账号密码)");
    }

    // 存一次档(要在主循环里调)，结果说一句
    internal static bool SaveNow(string why)
    {
        bool saved = WorldSave.Save(out string detail);
        _lastSaveAt = Uptime.Elapsed.TotalSeconds;
        LastSaveResult = (saved ? "已存档" : "没存成") + "（" + why + "）：" + detail;
        Console.WriteLine("  " + LastSaveResult);
        return saved;
    }

    // 读最近的一份存档(要在主循环里调)：排进加载队列，主循环接着走
    private static bool Resume()
    {
        bool queued = WorldSave.Load(out string which);
        if (!queued) return false;
        _resuming = true;
        _saveWhenReady = false;
        Console.WriteLine("  读档: " + Path.Combine(WorldSave.Root, which) + (ServerRoutes.ScenarioName.Length > 0 ? "（" + ServerRoutes.ScenarioName + "）" : ""));
        return true;
    }

    private static bool _wasLoading;
    private static readonly Stopwatch LoadClock = new();

    // 预设剧本按编号记着(ming_qing)：手机上显示它的名字(明清鼎革)
    private static string DisplayName(string key)
    {
        var era = WorldMapData.Eras?.FirstOrDefault(item => item.id == key);
        return era != null ? era.Name : key;
    }

    // ── 世界时间怎么往前走 ──
    // 主循环转一圈，世界该走"现实过了多久 × 流速"这么多。以前一圈就是一步：流速调到十倍、这一圈又算得久，
    // 一步就跨两秒半的世界时间(半个月)——行军一步只结一拍、欠的丢掉，国家行为一步一个，月结"下个月到了当场结完"把这一步再撑长，
    // 日期照走、军队和决议反而比常速稀(用户 2026-11-16 "只是单纯的时间变快了""移动速度和进攻时间依旧很慢")。
    // 现在一圈分成几步走，一步至多跨 MaxSliceSeconds 的世界时间，每一步都是完整的一步(行为、行军、月结、后台各走各的)；
    // 一圈算满 RoundBudgetSeconds 还没走完的，余下的不走了——世界照算得过来的速度走，实际流速低于设定值，
    // 报给管理页(见 Pace、TerminalHost.ActualSpeedPercent)，看得出是算力不够
    // (算不过来时曾把一步放宽到半秒：那时每一步都要把各国各城过一遍，步子大一倍固定开销省一半。城市改成每城每秒更新一回、
    //  国家行为按世界时间补步以后这笔固定开销没有了，实测步子放宽反而每世界秒多花四分之一，2026-11-17 撤掉)
    private const float MaxSliceSeconds = 0.25f, MaxRoundSeconds = 0.25f;
    // 上一圈没走完(算不过来)
    private static bool _lagging;
    private const double RoundBudgetSeconds = 0.24d;
    // 后台的分帧活计(人口、财政、稳定……)每一步能用的时间：照这一步跨的世界时间给，每世界秒这么多毫秒
    private const double BudgetPerWorldSecond = 200d;
    internal static long Slices;

    // baseSeconds：这一圈该走的时间，没乘终端流速(那一层在 calculateCurElapsed 的补丁里乘)。返回实际走了多少世界秒
    internal static float Round(MapBox world, Action modUpdate, float baseSeconds)
    {
        float factor = Math.Max(0.01f, TerminalHost.SpeedFactor);
        int slices = Math.Max(1, (int)Math.Ceiling(baseSeconds * factor / MaxSliceSeconds));
        float slice = baseSeconds / slices;
        long started = Stopwatch.GetTimestamp();
        bool ready = Config.game_loaded && !SmoothLoader.isLoading();
        double worldBefore = world.getCurWorldTime();
        int done = 0;
        for (; done < slices; done++)
        {
            if (done > 0)
            {
                if (Stopwatch.GetElapsedTime(started).TotalSeconds >= RoundBudgetSeconds) break;
                // 每一步各算一帧(模组里按帧限频、按帧作废的缓存照常)
                Time.frameCount++;
            }
            SimulationFrameBudget.ServerMilliseconds = Math.Clamp(BudgetPerWorldSecond * slice * factor, 12d, 250d);
            Step(world, modUpdate, slice);
            Slices++;
        }
        _lagging = done < slices;
        _roundLoad = _lagging ? 1d : Stopwatch.GetElapsedTime(started).TotalSeconds / RoundBudgetSeconds;
        // 月结积压时世界可能停在月界，按实际推进量报流速。
        return ready && Config.game_loaded && !SmoothLoader.isLoading()
            ? (float)Math.Max(0d, world.getCurWorldTime() - worldBefore)
            : 0f;
    }

    // 排查用(--profile)：各计时段自开跑以来的累计，折成每个世界月多少毫秒(嵌套的段各算各的，上下级不能相加)
    private static void PrintLedger(double worldSeconds)
    {
        double months = Math.Max(0.2d, worldSeconds / Date.SecondsPerMonth);
        Console.WriteLine("  每世界月的账(共 " + months.ToString("0.0") + " 个月；毫秒/月 · 次/月 · 每次微秒)：");
        foreach (KeyValuePair<string, (long ticks, long calls)> pair in FrameProfiler.Totals.OrderByDescending(item => item.Value.ticks).Take(70))
        {
            double ms = pair.Value.ticks * 1000d / Stopwatch.Frequency;
            Console.WriteLine("    " + (ms / months).ToString("0.0").PadLeft(7) + "  " + (pair.Value.calls / months).ToString("0").PadLeft(7) + "  " +
                              (ms * 1000d / Math.Max(1, pair.Value.calls)).ToString("0").PadLeft(7) + "  " + pair.Key);
        }
    }

    // 实际流速：每两秒看一回这段时间世界走了多少。世界没在走(暂停、开局中、还没有世界)时不报
    private static double _paceWorld, _paceReal;

    private static void Pace(float walked, float delta, float baseSpeed, MapBox world)
    {
        bool running = Config.game_loaded && !Config.paused && !SmoothLoader.isLoading() && world.cities.Count > 0;
        if (!running)
        {
            _paceWorld = _paceReal = 0d;
            TerminalHost.ActualSpeedPercent = -1;
            return;
        }
        _paceWorld += walked;
        _paceReal += delta;
        if (_paceReal < 2d) return;
        TerminalHost.ActualSpeedPercent = (int)Math.Round(_paceWorld / (_paceReal * baseSpeed) * 100d);
        // 攒月份按世界真正的倍数比(底速 × 终端流速；排查用的 --speed 走底速，终端那档是默认)
        TuneStretch(baseSpeed * Math.Max(0.01f, TerminalHost.SpeedFactor) * 100d, _paceWorld / _paceReal * 100d);
        _paceWorld = _paceReal = 0d;
    }

    // 算不过来时把城市的经济与人口增长攒两三个月结一回(见 CityPopulationSystem.EconomyStretchMonths)：这两样本来就按经过的月数补量，
    // 总量不少，全图每月省下三分之一到三分之二的经济结算。只在设定流速一千以上、实际流速又跟不上时才攒：
    // 一千到两千至多两个月，两千以上至多三个月；跟得上并且一圈还有三成余量、连着半分钟都这样才收回一个月。--no-stretch 关掉
    private static bool _stretchOff;
    private static int _stretchBehind, _stretchEase;
    private static double _roundLoad;

    private static void TuneStretch(double set, double actual)
    {
        int cap = _stretchOff ? 1 : set > 2000d ? 3 : set > 1000d ? 2 : 1;
        int now = CityPopulationSystem.EconomyStretchMonths, next = now;
        bool behind = actual < set * 0.92d;
        if (now > cap) next = cap;
        else if (behind)
        {
            _stretchEase = 0;
            if (++_stretchBehind >= 2 && now < cap)
            {
                next = now + 1;
                _stretchBehind = 0;
            }
        }
        else
        {
            _stretchBehind = 0;
            if (_roundLoad < 0.7d && ++_stretchEase >= 15 && now > 1)
            {
                next = now - 1;
                _stretchEase = 0;
            }
        }
        if (next == now) return;
        CityPopulationSystem.EconomyStretchMonths = next;
        Console.WriteLine(next > 1
            ? "[流速] 设定 " + set.ToString("0") + "%、实际 " + actual.ToString("0") + "%：降频，经济与人口增长、国家行为、城市更新、军团征召改为 " + next + " 个月一轮(见 SimulationStretch)"
            : "[流速] 算得过来了：取消降频");
    }

    // 主循环的一步：网络线程排过来的事先办；开局的加载步骤没走完就接着走(一步里至多用 50 毫秒)，走完了世界才往前走
    internal static void Step(MapBox world, Action modUpdate, float seconds)
    {
        while (ServerRoutes.MainThread.TryDequeue(out Action job))
        {
            try
            {
                job();
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("[error] " + exception.Message);
            }
        }
        if (SmoothLoader.isLoading())
        {
            if (!_wasLoading)
            {
                _wasLoading = true;
                LoadClock.Restart();
            }
            var slice = Stopwatch.StartNew();
            string step = "";
            while (slice.ElapsedMilliseconds < 50 && SmoothLoader.isLoading())
            {
                // 读档时哪一步出了错都算这份存档读坏了(以前只管世界核心那几步；模组那份数据的步骤出错照样"就绪"，
                // 半截的世界随后被自动存档存回去，盖掉好的)。开局的步骤出错照旧往外报
                try
                {
                    SmoothLoader.RunNext();
                }
                catch (Exception exception) when (_resuming)
                {
                    WorldSave.FailLoad(SmoothLoader.CurrentStep, exception);
                }
                ShimCities.Refresh();
                if (SmoothLoader.CurrentStep == step) continue;
                step = SmoothLoader.CurrentStep;
                ServerRoutes.ScenarioStep = step;
                if (Shim.Verbose) Console.WriteLine("  · " + step);
            }
            if (!SmoothLoader.isLoading())
            {
                _wasLoading = false;
                bool resumed = _resuming;
                _resuming = false;
                // 步骤都没报错、读回来的世界却不完整的，也算读坏了(见 WorldSave.VerifyLoaded)
                if (resumed) WorldSave.VerifyLoaded();
                // 存档读到一半出了错：半截世界不能留着跑(更不能存回去盖掉好的)，清掉
                if (resumed && WorldSave.LoadFailed)
                {
                    string broken = WorldSave.LoadError;
                    world.clearWorld();
                    WorldSave.PendingSeats = null;
                    // 主档读到一半坏了：改读备份(见 WorldSave.LoadFallback)
                    if (WorldSave.LoadFallback(out string fallback))
                    {
                        _resuming = true;
                        Console.Error.WriteLine("[error] 存档读到一半出错(" + broken + ")，改读备份 " + fallback);
                        return;
                    }
                    ServerRoutes.ScenarioState = "failed";
                    ServerRoutes.ScenarioDetail = "存档读不出来: " + WorldSave.LoadError;
                    Console.Error.WriteLine("[error] " + ServerRoutes.ScenarioDetail + "。主档、备份都读不出来(主档挪到了 save.bad 留查，备份没动)；用 scenario <剧本> 重新开局。");
                    return;
                }
                WorldMapGenerator.MarkDone();
                if (ServerRoutes.ScenarioState == "loading") ServerRoutes.ScenarioState = world.cities.Count > 0 ? "ready" : "failed";
                if (ServerRoutes.ScenarioState == "failed" && ServerRoutes.ScenarioDetail.Length == 0) ServerRoutes.ScenarioDetail = resumed ? "存档里一座城也没有" : "开局后一座城也没有";
                Console.WriteLine("  世界已就绪：" + world.kingdoms.Count + " 国，" + world.cities.Count + " 城，" + world.units.Count + " 人，用时 " + LoadClock.ElapsedMilliseconds + " 毫秒");
                // 旧世界(换剧本、读档前的那一个)这时已全不在了：彻底回收一次、整理大对象堆，把内存还给系统。
                // 小内存的服务器上不这么做，旧世界占的那一大块迟迟不退，挤进交换区，整台机器卡住(存档、开局一次十几分钟)
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
                Console.WriteLine("  回收旧世界后占用内存 " + (Environment.WorkingSet >> 20) + " MB");
                _lastSaveAt = Uptime.Elapsed.TotalSeconds;
                if (resumed) Console.WriteLine("  读回: " + WorldSave.Digest());
                if (resumed && _verify)
                {
                    string verify = Path.Combine(WorldSave.Root, "save.verify");
                    Directory.CreateDirectory(verify);
                    WorldSave.WriteWorld(verify);
                }
                // 新开的局先存一份：这之后哪怕马上断电，下回也接得上
                else if (_saveWhenReady && world.cities.Count > 0 && Config.game_loaded) SaveNow("开局");
                _saveWhenReady = false;
            }
        }
        ShimCities.Refresh();
        world.FrameSeconds = seconds;
        float elapsed = world.calculateCurElapsed();
        if (elapsed > 0f && Config.game_loaded && !Config.paused && !SmoothLoader.isLoading())
        {
            world.Advance(elapsed);
            // 国、城、人各自的行为任务(立君、收税、城主、官职、纳妾……，见 ServerAi)
            if (world.cities.Count > 0) ServerAi.Tick(world, elapsed);
        }
        world.Update();
        modUpdate();
        // 城乡的更新(村镇、厂区的自建)：游戏里挂在画图的钩子上，核心不画图，在这里走(见 PureMapPatch.HeadlessTick)
        if (Config.game_loaded && !Config.paused && !SmoothLoader.isLoading() && world.cities.Count > 0)
            EmpireCraft.Scripts.GamePatches.PureMapPatch.HeadlessTick();
    }

    // 按剧本开局：走模组自己的"生成世界地图"那一套。name 是预设剧本的名字、自定剧本的文件夹名，或一个文件夹的路径
    private static bool StartScenario(string scenario, string frameId, int sizeIndex)
    {
        string requested = scenario;
        if (!WorldMapData.EnsureLoaded() || !EarthTerrain.EnsureLoaded())
        {
            ServerRoutes.ScenarioDetail = "世界地图的数据读不出来(数据目录里要有 WorldMaps)";
            Console.Error.WriteLine(ServerRoutes.ScenarioDetail);
            return false;
        }
        // 给的是"custom/文件夹名"(上传来的剧本)或一个文件夹的完整路径：只当自定剧本读，哪怕文件夹同某个预设剧本重名
        bool uploaded = scenario.StartsWith("custom/", StringComparison.Ordinal);
        if (uploaded) scenario = Path.Combine(WorldMapData.CustomFolder, scenario.Substring("custom/".Length));
        bool byFolder = uploaded || Path.IsPathRooted(scenario);
        WorldMapEra era = byFolder ? null : WorldMapData.Eras.FirstOrDefault(item => item.id == scenario);
        if (era == null)
        {
            string folder = byFolder || Directory.Exists(scenario) ? Path.GetFullPath(scenario) : Path.Combine(WorldMapData.CustomFolder, scenario);
            string file = Path.Combine(folder, WorldMapData.CustomFile);
            if (!File.Exists(file))
            {
                ServerRoutes.ScenarioDetail = "找不到剧本 " + scenario;
                Console.Error.WriteLine(ServerRoutes.ScenarioDetail + "。预设剧本有：" + string.Join("、", WorldMapData.Eras.Select(item => item.id)));
                return false;
            }
            try
            {
                era = JsonConvert.DeserializeObject<WorldMapEra>(File.ReadAllText(file));
            }
            catch (Exception exception)
            {
                ServerRoutes.ScenarioDetail = "剧本文件读不出来: " + exception.Message;
                Console.Error.WriteLine(ServerRoutes.ScenarioDetail);
                return false;
            }
            if (era == null) return false;
            era.folder = folder;
            era.id = "custom/" + Path.GetFileName(folder);
        }
        WorldMapFrame frame = EarthTerrain.Frames.FirstOrDefault(item => item.id == (frameId ?? era.frame)) ?? EarthTerrain.Frames[0];
        if (RelaunchFor(requested, frame.id, sizeIndex)) return true;
        Console.WriteLine("  剧本: " + era.id + "（" + era.Name + "），范围 " + frame.id + "，大小第 " + sizeIndex + " 档");
        ServerRoutes.ScenarioName = byFolder ? Path.GetFileName(scenario.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) : scenario;
        ServerRoutes.ScenarioState = "loading";
        ServerRoutes.ScenarioDetail = "";
        // 记下这一局是怎么开的：重开(reset)时照样再来一遍
        ServerRoutes.ScenarioKey = !era.Custom ? era.id
            : string.Equals(Path.GetDirectoryName(era.folder), Path.GetFullPath(WorldMapData.CustomFolder), StringComparison.OrdinalIgnoreCase) ? era.id : era.folder;
        ServerRoutes.ScenarioFrame = frame.id;
        ServerRoutes.ScenarioSize = sizeIndex;
        WorldTip.ShimLast = "";
        // 换世界：各席位所领的君主交还
        TerminalHost.ResetWorldState();
        ServerAi.Reset();
        // 眼下的存档挪去归档(新世界就绪后另存)
        string archived = WorldSave.ArchiveCurrent();
        if (archived != null) Console.WriteLine("  原来的存档挪到了 " + archived);
        WorldSave.PendingSeats = null;
        _resuming = false;
        _saveWhenReady = true;
        WorldMapGenerator.Start(frame, sizeIndex, era);
        if (!SmoothLoader.isLoading())
        {
            ServerRoutes.ScenarioState = "failed";
            ServerRoutes.ScenarioDetail = WorldTip.ShimLast.Length > 0 ? WorldTip.ShimLast : "开局没排上(剧本或地图数据有问题)";
            Console.Error.WriteLine("  开局没成: " + ServerRoutes.ScenarioDetail);
            return false;
        }
        return true;
    }

    // 已经有一个世界时换剧本：在 systemd 底下(Restart=always)不在这个进程里开新局，记下剧本、挪走存档、退出，
    // 由系统拉起一个干净的进程再开。旧世界的内存在同一进程里回收不干净，小内存的机器上新旧两个世界叠在一起
    // 就挤进交换区(2G 内存的机器上换到大一档的剧本，核心卡得连不上、大厅里也没了)。
    // 不在 systemd 底下(自己在电脑上跑)照旧在进程里换，免得退出了没人拉起。
    private static bool RelaunchFor(string scenario, string frameId, int sizeIndex)
    {
        bool hasWorld = World.world != null && (World.world.cities.Count > 0 || SmoothLoader.isLoading());
        bool supervised = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("INVOCATION_ID"))
                          || Environment.GetEnvironmentVariable("EMPIRECRAFT_RELAUNCH") == "1";
        if (!hasWorld || !supervised) return false;
        try
        {
            var pending = new Newtonsoft.Json.Linq.JObject { ["scenario"] = scenario, ["frame"] = frameId, ["size"] = sizeIndex };
            File.WriteAllText(Path.Combine(WorldSave.Root, PendingFile), pending.ToString());
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("  换剧本的记录写不了，就在这个进程里换: " + exception.Message);
            return false;
        }
        TerminalHost.ResetWorldState();
        string archived = WorldSave.ArchiveCurrent();
        if (archived != null) Console.WriteLine("  原来的存档挪到了 " + archived);
        Console.WriteLine("  换剧本 " + scenario + "：进程重启腾出内存后开局");
        ServerRoutes.ScenarioState = "loading";
        _relaunch = true;
        _stop = true;
        return true;
    }

    // 模组的初始化：照游戏里加载模组时那一套走(读文字表、挂补丁、登记各种内容、读设置)
    private static ModClass Boot()
    {
        var clock = Stopwatch.StartNew();
        ModClass mod = new GameObject("EmpireCraft").AddComponent<ModClass>();
        try
        {
            mod.OnLoad(ModClass._declare, mod.gameObject);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("[error] 模组初始化中断: " + exception);
        }
        int patched = 0, inlinable = 0;
        foreach (MethodBase method in HarmonyLib.Harmony.GetAllPatchedMethods())
        {
            patched++;
            // 挂了补丁的方法不许被内联，否则调用处绕过补丁(模组补自己的方法不在此列：那些在头一回调用前就挂好了)
            if ((method.MethodImplementationFlags & MethodImplAttributes.NoInlining) != 0 || method.DeclaringType?.Namespace?.StartsWith("EmpireCraft") == true) continue;
            inlinable++;
            if (Shim.Verbose) Console.WriteLine("[替身] 挂了补丁却可能被内联: " + method.DeclaringType?.Name + "." + method.Name);
        }
        Console.WriteLine("  模组初始化 " + clock.ElapsedMilliseconds + " 毫秒，挂上补丁的方法 " + patched + " 个" + (inlinable > 0 ? "(其中 " + inlinable + " 个没标不许内联)" : ""));
        // 补丁挂不上，模组的大半逻辑就接不进来(行政区、城名、台账都靠它)：这种情形不能悄悄往下跑
        if (patched < 100)
            Console.Error.WriteLine("[error] 模组的补丁没挂上(只有 " + patched + " 个)。多半是按单文件发布的：发布时不要加 PublishSingleFile，" +
                                    "程序旁边要有 libclrjit.so(Windows 上是 clrjit.dll)。眼下这样跑出来的世界是不对的。");
        return mod;
    }

    // 排查用：把每处空引用之类的异常头一回出现时的调用栈打出来(模组里很多地方接住异常只留一句话)
    private static void Trace()
    {
        var seen = new HashSet<string>();
        AppDomain.CurrentDomain.FirstChanceException += (_, raised) =>
        {
            if (raised.Exception is not NullReferenceException and not InvalidCastException and not KeyNotFoundException and not ArgumentNullException) return;
            string[] frames = new StackTrace(1, true).ToString().Split('\n');
            string where = (raised.Exception.StackTrace ?? "").Split('\n')[0].Trim();
            lock (seen)
                if (!seen.Add(where)) return;
            Console.WriteLine("[trace] " + raised.Exception.GetType().Name + ": " + raised.Exception.Message + "\n   抛出处 " + where + "\n" + string.Join("\n", frames.Take(10)));
        };
    }

    // 从程序所在的目录往上找模组的数据目录
    private static string FindData()
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at != null; at = at.Parent)
            if (File.Exists(Path.Combine(at.FullName, "Terminal", "index.html")) && Directory.Exists(Path.Combine(at.FullName, "Locales")))
                return at.FullName;
        return null;
    }

    private static void ReadConsole()
    {
        while (!_stop)
        {
            string line;
            try
            {
                line = Console.ReadLine();
            }
            catch (Exception)
            {
                return;
            }
            // 没有控制台(后台运行、输入重定向到空)：不再读
            if (line == null) return;
            string[] words = line.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) continue;
            string argument = words.Length > 1 ? words[1].Trim() : "";
            switch (words[0].ToLowerInvariant())
            {
                case "quit" or "exit" or "stop":
                    _stop = true;
                    break;
                case "save":
                    ServerRoutes.MainThread.Enqueue(() => SaveNow("手动"));
                    break;
                case "load":
                    // 退回上次存档(这之后的进展不要了)
                    ServerRoutes.MainThread.Enqueue(() =>
                    {
                        if (!WorldSave.Exists) Console.WriteLine("没有存档");
                        else if (!Resume()) Console.WriteLine("存档读不出来");
                    });
                    break;
                case "status":
                    if (TerminalHost.LobbyEnabled)
                        Console.WriteLine("联机大厅 " + TerminalHost.LobbySocket + "：" + (TerminalHost.LobbyOnline ? "已接上，房间 " + TerminalHost.RoomUrl : "没接上(" + (TerminalHost.LobbyError ?? TerminalHost.LobbyState) + ")"));
                    Console.WriteLine("端口 " + TerminalHost.Port + (TerminalHost.Running ? " 开着" : " 没开") + " · 账号 " + ServerRoutes.Accounts.Count + " · 席位 " + TerminalHost.Seats().Count +
                                      " · " + (World.world.cities.Count == 0 ? "还没有世界" : Date.getCurrentYear() + " 年 " + Date.getCurrentMonth() + " 月，" + World.world.kingdoms.Count + " 国 " +
                                                                                          World.world.cities.Count + " 城"));
                    Console.WriteLine("存档 " + (WorldSave.Exists ? "上回 " + (WorldSave.LastSaved == DateTime.MinValue ? "不详" : WorldSave.LastSaved.ToLocalTime().ToString("MM-dd HH:mm:ss")) : "还没有") +
                                      " · " + (_config.autosave_minutes > 0 ? "每 " + _config.autosave_minutes + " 分钟自动存" : "不自动存(配置文件 autosave_minutes)"));
                    break;
                case "admin":
                    AnnounceAdmin();
                    break;
                case "detach":
                    Detach(argument);
                    break;
                case "adminlink":
                    // 模组拉起的核心(CoreHost)要打开管理页时问这句：回一行"管理页: <地址>"，地址后不跟别的字
                    Console.WriteLine("管理页: " + AdminLink());
                    break;
                case "accounts":
                    foreach (Accounts.Account account in ServerRoutes.Accounts.List())
                        Console.WriteLine("  " + account.user + "  注册 " + account.created + "  上次登录 " + account.last);
                    Console.WriteLine("共 " + ServerRoutes.Accounts.Count + " 个账号");
                    break;
                case "deluser":
                    string seat = ServerRoutes.Accounts.Delete(argument);
                    if (seat == null) Console.WriteLine("没有这个账号: " + argument);
                    else
                    {
                        if (seat.Length > 0) ServerRoutes.MainThread.Enqueue(() => TerminalHost.DropSeat(seat));
                        Console.WriteLine("已销号: " + argument);
                    }
                    break;
                case "reset":
                    if (ServerRoutes.ScenarioKey.Length == 0) Console.WriteLine("眼下没有按剧本开的局；用 scenario <剧本> 开一局");
                    else
                        ServerRoutes.MainThread.Enqueue(() => StartScenario(ServerRoutes.ScenarioKey, ServerRoutes.ScenarioFrame.Length > 0 ? ServerRoutes.ScenarioFrame : null,
                            ServerRoutes.ScenarioSize >= 0 ? ServerRoutes.ScenarioSize : _size));
                    break;
                case "scenario":
                    if (argument.Length == 0) Console.WriteLine("用法：scenario <预设剧本名或自定剧本文件夹>");
                    else ServerRoutes.MainThread.Enqueue(() => StartScenario(argument, null, _size));
                    break;
                case "settings":
                    foreach (ModConfigItem item in ModClass.modConfig?.Items() ?? Enumerable.Empty<ModConfigItem>())
                        Console.WriteLine("  " + item.Id + " = " + (item.Type == 0 ? (item.BoolVal ? "true" : "false") : item.TextVal) + "    " + LM.Get(item.Id));
                    Console.WriteLine("改：set <设置项> <值>");
                    break;
                case "set":
                    string[] pair = argument.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                    if (pair.Length == 0) Console.WriteLine("用法：set <设置项> <值>(开关写 true / false)");
                    else
                        ServerRoutes.MainThread.Enqueue(() =>
                            Console.WriteLine(ModClass.modConfig != null && ModClass.modConfig.Set(pair[0], pair.Length > 1 ? pair[1] : "") ? "已改 " + pair[0] : "没有这个设置项: " + pair[0]));
                    break;
                case "laws":
                    foreach (WorldLawAsset law in AssetManager.world_laws_library.list.Where(law => law.id.StartsWith("empirecraft_")))
                        Console.WriteLine("  " + law.id + " = " + (law.isEnabled() ? "on" : "off") + "    " + LM.Get(law.id + "_title"));
                    Console.WriteLine("改：law <法则> on|off");
                    break;
                case "law":
                    string[] lawPair = argument.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                    if (lawPair.Length < 2) Console.WriteLine("用法：law <法则> on|off");
                    else
                        ServerRoutes.MainThread.Enqueue(() =>
                            Console.WriteLine(ServerRoutes.SetLaw(lawPair[0], lawPair[1] is "on" or "true" or "1") ? "已改 " + lawPair[0] : "没有这条法则(或还没有世界): " + lawPair[0]));
                    break;
                case "miss":
                    Console.WriteLine("还没实现的原版接口 " + Shim.MissingKinds + " 种，调用最多的：");
                    Console.Write(Shim.Report());
                    break;
                default:
                    Console.WriteLine("命令：status · save · load · admin · accounts · deluser <账号> · scenario <剧本> · reset · settings · set <项> <值> · laws · law <法则> on|off · miss · quit");
                    break;
            }
        }
    }
}
