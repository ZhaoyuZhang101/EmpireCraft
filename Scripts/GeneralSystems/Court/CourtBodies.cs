using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.ActorAI;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 纯净地图下哪些实体留在地图上(2026-12-03 第 7 期 7.6 收尾，见 Docs/virtual-people-phase7-2026-12-01.md「7.6 收尾」)。
// 7.1~7.5 把在任、派系、科名、储君、名将权臣外戚、君主城主都改成了按人记，留实体的理由大多没了；以前的留存判定
// (在任的、要紧贵族、派系成员、进士贡士举人、名将要角一律留着)让零散落成的人永远不走。现在纯净地图只留：
//   · 必留(MustStay)：收藏的、镜头跟着的、剧本有戏的、原版谋划挂着的与原版谋划的目标、古战接管的、原版君主城主实体
//     (古战的国城、还没转换的旧档)、带兵的统领、任着还要实体的官位的(古战的城与国)、爵位还按实体记的(法定爵位、恩赏爵位、
//     名下有头衔的非君主)、朝堂上的人却没有族谱身份的(并回就丢人)；
//   · 办事租约(Lease)：从人口里落成、生成的人(为立国、即位、写书、成婚这些事)记一个租约，租约内不并，过期且不在必留之列，
//     月度并入就把他并回人口——君主、城主、官员、名将、配偶一样(以前只有君主有 KingdomRulers.FoldIdle 的闲置并回)。
//     办完当场不要的照旧 PersonRef.Release 并回，不等租约。
// 旧档(读档时一次)：用同一口径把旧版留下的朝堂实体并回(先备份，分帧并、按类计数记日志)；备份没成功的这一局照旧口径留着，不冒险。
// 转换做完记进存档(court_bodies_converted)，之后读这份档不再转、不再备份；租约也跟着存档走(court_leases)。
public static class CourtBodies
{
    #region 办事租约

    // 落成后留在地图上的最短时长(游戏月)：当帧办不完、隔几天还要用他的事(即位后头几轮王位检查、立国后的头几次结算)用得上
    private const int LeaseMonths = 2;
    private static readonly Dictionary<long, double> Leases = new();
    private static readonly object Gate = new();

    // 记租约(纯净地图下从人口里生成的人都记，见 CityPopulationSystem.SpawnFromGroup；虚拟族人落成也走那里)
    public static void Lease(Actor actor)
    {
        if (!PureMapMode.Enabled || actor?.data == null || World.world == null) return;
        double now = World.world.getCurWorldTime();
        lock (Gate)
        {
            if (Leases.Count >= 4096) PruneLocked();
            Leases[actor.data.id] = now;
        }
    }

    // 租约内(过期的顺手删掉)
    public static bool Leased(Actor actor)
    {
        if (actor?.data == null || World.world == null) return false;
        lock (Gate)
        {
            if (Leases.Count == 0 || !Leases.TryGetValue(actor.data.id, out double since)) return false;
            if (Live(since)) return true;
            Leases.Remove(actor.data.id);
            return false;
        }
    }

    // 事办完、不必等租约(调用处已确定他之后用不上实体)
    public static void EndLease(Actor actor)
    {
        if (actor?.data == null) return;
        lock (Gate) Leases.Remove(actor.data.id);
    }

    private static bool Live(double since)
    {
        double now = World.world.getCurWorldTime();
        return now >= since && Date.getMonthsSince(since) < LeaseMonths;
    }

    private static void PruneLocked()
    {
        foreach (long id in Leases.Where(pair => !Live(pair.Value)).Select(pair => pair.Key).ToList()) Leases.Remove(id);
    }

    // 租约跟着存档走(SaveData.court_leases：单位编号 → 落成时刻)：不存的话读档后头一次扫(10 秒)就把存档前两个月内
    // 为办事落成的人并掉，后续还要用实体的事(即位后的王位检查、立国后的结算)就断了。过期的不存
    public static Dictionary<long, double> ExportLeases()
    {
        if (!PureMapMode.Enabled || World.world == null) return null;
        lock (Gate)
        {
            PruneLocked();
            return Leases.Count == 0 ? null : new Dictionary<long, double>(Leases);
        }
    }

    // 读档(DataManager，ResetWorldState 之后)
    public static void ImportLeases(Dictionary<long, double> saved)
    {
        lock (Gate)
        {
            Leases.Clear();
            if (!PureMapMode.Enabled || saved == null) return;
            foreach (KeyValuePair<long, double> pair in saved)
                if (pair.Key > 0 && Leases.Count < 4096) Leases[pair.Key] = pair.Value;
        }
    }

    // 清世界(读档、新世界之前，见 SaveManagerPatch)：租约与上一局的转换状态都清掉。
    // 新世界没有旧版留下的朝堂实体，纯净地图下直接算"已转换"(读档时 ScheduleConversion 再按存档里的标记改)
    public static void ResetWorldState()
    {
        lock (Gate) Leases.Clear();
        _pending = false;
        _hold = false;
        _queue.Clear();
        _cursor = 0;
        _folded.Clear();
        _kept.Clear();
        _touched.Clear();
        _converted = PureMapMode.Enabled;
    }

    #endregion

    #region 必留

    // 纯净地图下非留不可的实体(月度并入、读档转换、君主落脚同一口径；租约另看 Leased)
    public static bool MustStay(Actor actor)
    {
        if (actor?.data == null || actor.isRekt()) return true;
        if (actor.isFavorite() || actor.isCameraFollowingUnit()) return true;
        if (WorldMap.ScenarioEventSystem.IsScripted(actor)) return true;
        // 原版自己的谋划(发起的、被针对的)还要实体
        if (DecisionSystem.PinsBody(actor) || CityPopulationSystem.IsPlotTarget(actor)) return true;
        if (AncientWarfareCompatibility.OwnsObject(actor)) return true;
        // 原版君主城主实体：古战接管的国城(那边照原版)，读档还没转换的旧档(转换那边会处理)
        if (actor.isKing() || actor.isCityLeader()) return true;
        if (CorpsSystem.IsGeneral(actor)) return true;
        if (HoldsBodyOffice(actor)) return true;
        // 爵位还按实体认的：法定爵位(Empire.GetLivingLegalPeerageHolder 只认地图上的人)、恩赏爵位、名下有头衔的非君主
        // (君主的头衔并回时记回国里、按人认，见 TitleHolders.Detach；别人的并回会放掉)
        if (actor.HasVirtualEnfeoff() || actor.HasHonoraryPeerage()) return true;
        ActorExtension.ActorExtraData extra = actor.GetOrCreate();
        if (extra.owned_title?.Count > 0 && !actor.IsRulerPerson()) return true;
        // 朝堂上的人没有族谱身份：并回人口就丢了这个人(官位、派系、君位都跟着空)，留着
        if (actor.GetPersonalIdentity() == null && (actor.IsOnOffice() || actor.IsRulerPerson() || actor.GetFaction() != null))
        {
            actor.CheckSpecificClan();
            if (actor.GetPersonalIdentity() == null) return true;
        }
        return false;
    }

    // 任着还要实体的官位(古战接管的城、国，见 OfficeObject.RequiresBody)
    public static bool HoldsBodyOffice(Actor actor)
    {
        ActorExtension.ActorExtraData data = actor.GetOrCreate();
        return data.is_on_office && OfficeManager.Offices.TryGetValue(data.OfficeId, out OfficeObject office) && office != null &&
               office.actor_id == actor.getID() && office.RequiresBody;
    }

    #endregion

    #region 旧档转换(读档时一次)

    private static bool _pending;
    private static bool _hold;
    private static string _root;
    // 这一局的朝堂实体已按 7.6 口径转换过(或本来就没有旧版实体：新世界、存档里记着已转换)。
    // 存档时记进 SaveData.court_bodies_converted，有这个标记的档读档时不再转、不再备份
    private static bool _converted;
    // 分帧并回(大档一次几百上千人，一帧并完会卡一下)：挑好的人排队，每帧并 FoldsPerFrame 人
    private const int FoldsPerFrame = 200;
    private static readonly List<Actor> _queue = new();
    private static int _cursor;
    private static readonly Dictionary<string, int> _folded = new();
    private static readonly Dictionary<string, int> _kept = new();
    private static readonly HashSet<City> _touched = new();

    private static bool Converting => _cursor < _queue.Count;

    // 读档还没转换完(或备份没成功)：留存判定照旧口径(见 CityPopulationSystem.IsNotable)，旧档的朝堂实体不在备份之前被并掉
    public static bool Holding => _pending || _hold || Converting;

    // 存档时记的标记：纯净地图下转换做完了。没转完(备份失败、分帧还在并)的记假，下回读档接着转
    public static bool Converted => PureMapMode.Enabled && _converted && !Holding;

    // 读档末尾(DataManager，紧跟城主、君主的 ScheduleConversion)。converted：存档里记着已转换(旧档没有这个标记，当没转过)
    public static void ScheduleConversion(string loadRootPath, bool converted = false)
    {
        _converted = PureMapMode.Enabled && converted;
        _pending = PureMapMode.Enabled && !converted;
        _hold = false;
        _root = loadRootPath;
        _queue.Clear();
        _cursor = 0;
    }

    // 每帧(ModClass.Update，排在城主、君主转换之后)：读完档才转，只转一次；挑好人以后每帧并一批
    public static void TickConversion()
    {
        if (Converting)
        {
            try
            {
                FoldBatch();
            }
            catch (Exception exception)
            {
                _hold = true;
                _queue.Clear();
                _cursor = 0;
                LogService.LogError($"[EmpireCraft] 朝堂实体转纯数据中途失败(余下的这一局照旧留着): {exception}");
            }
            return;
        }
        if (!_pending) return;
        if (World.world?.units == null || !Config.game_loaded || SmoothLoader.isLoading()) return;
        _pending = false;
        if (!PureMapMode.Enabled) return;
        try
        {
            Convert();
        }
        catch (Exception exception)
        {
            _hold = true;
            _queue.Clear();
            _cursor = 0;
            LogService.LogError($"[EmpireCraft] 朝堂实体转纯数据失败(这一局照旧留着): {exception}");
        }
    }

    // 旧档的朝堂实体(在任官员、要紧贵族、派系成员、科名、名将要角、妃嫔……)按收紧后的口径并回人口：
    // 官位(不要实体的)、阁员、派系、官身科名跟人走(PersonExtras.StaysAtCourt/Inherit)，君主的头衔记回国里(TitleHolders)。
    // 只动旧口径下留着、新口径下不留的人；普通人照月度并入走。必留的、不在城里的、没有族谱身份又补不上的、
    // 租约内的(存档前刚为办事落成的)挑人时就排除——只记"留"，不算要转的人，不为他们备份
    private static void Convert()
    {
        _folded.Clear();
        _kept.Clear();
        _touched.Clear();
        _queue.Clear();
        _cursor = 0;
        var targets = new List<Actor>();
        foreach (Actor actor in World.world.units.getSimpleList())
        {
            if (actor?.data == null || actor.isRekt() || !actor.isAlive() || actor.asset == null || !actor.asset.civ) continue;
            if (CityPopulationSystem.IsVehicle(actor) || CityPopulationSystem.IsSoldier(actor)) continue;
            Kingdom kingdom = actor.kingdom;
            if (kingdom?.data == null || kingdom.wild || kingdom.isRekt()) continue;
            if (!CityPopulationSystem.LegacyPureNotable(actor) || Leased(actor)) continue;
            if (MustStay(actor) || actor.city?.data == null || actor.city.isRekt() || actor.GetPersonalIdentity() == null)
            {
                Count(_kept, Kind(actor));
                continue;
            }
            targets.Add(actor);
        }
        if (targets.Count == 0)
        {
            _converted = true;
            if (_kept.Count > 0)
                LogService.LogInfo($"[EmpireCraft] 朝堂实体转纯数据：没有要并回的，留在地图上 {_kept.Values.Sum()} 人({Describe(_kept)})");
            return;
        }
#if !EC_SERVER
        // 备份先成功才转(同一份存档城主、君主转换时已备过的，认出来不再备)
        // 备份没成功也照转(同城主、君主转换)：以前就此停在旧规矩，每读一回档都再试再败，朝堂人物一直留在地图上，
        // 每月并回人口逐个判"要角留着"，旧档一直卡(玩家 2026-12-09"旧存档会很卡")
        if (SaveBackups.Once(_root, "朝堂转换前") == null)
            LogService.LogWarning($"[EmpireCraft] 朝堂实体转纯数据：存档备份没成功，照转 {targets.Count} 人");
#endif
        _queue.AddRange(targets);
        FoldBatch();
    }

    // 并一批；并完记日志、校准人口(同纯净地图清空普通人：实体转背景后当场按城校准，清户数缓存)
    private static void FoldBatch()
    {
        int end = Math.Min(_queue.Count, _cursor + FoldsPerFrame);
        int folded = 0;
        try
        {
            for (; _cursor < end; _cursor++)
            {
                Actor actor = _queue[_cursor];
                if (actor?.data == null || actor.isRekt() || !actor.isAlive()) continue;
                string kind = Kind(actor);
                try
                {
                    // 排队这几帧里情形变了的(成了统领、被收藏……)照留
                    City home = actor.city;
                    if (Leased(actor) || MustStay(actor) || home?.data == null || home.isRekt() || actor.GetPersonalIdentity() == null)
                    {
                        Count(_kept, kind);
                        continue;
                    }
                    if (CityPopulationSystem.DisbandIntoPopulation(actor, home))
                    {
                        Count(_folded, kind);
                        _touched.Add(home);
                        folded++;
                    }
                    else Count(_kept, kind);
                }
                catch (Exception exception)
                {
                    Count(_kept, kind);
                    LogService.LogWarning($"[EmpireCraft] 朝堂实体转纯数据跳过 {actor.data?.name}: {exception.Message}");
                }
            }
        }
        finally
        {
            foreach (City city in _touched)
                if (city?.data != null && !city.isRekt()) CityPopulationSystem.Census(city, CityPopulationSystem.Get(city), keepBackground: true);
            _touched.Clear();
            if (folded > 0) CityPopulationSystem.InvalidateHouseholdCaches();
        }
        if (Converting) return;
        _queue.Clear();
        _cursor = 0;
        _converted = true;
        LogService.LogInfo($"[EmpireCraft] 朝堂实体转纯数据：并回人口 {_folded.Values.Sum()} 人({Describe(_folded)})，" +
                           $"留在地图上 {_kept.Values.Sum()} 人({Describe(_kept)})");
        _folded.Clear();
        _kept.Clear();
    }

    // 旧口径为什么留他(只给日志分类)
    private static string Kind(Actor actor)
    {
        if (actor.IsRulerPerson()) return "君主";
        if (actor.IsCityLeaderPerson()) return "城主";
        if (actor.IsOnOffice()) return "在任官员";
        if (actor.GetFaction() != null) return "派系成员";
        if (actor.hasTrait("gongshi") || actor.hasTrait("jingshi") || actor.hasTrait("juren")) return "科名";
        if (PersonRef.Keeps(actor)) return "名将要角妃嫔";
        if (EmpireCaftActorJudgeClass.IsNoble(actor)) return "要紧贵族";
        return "其他";
    }

    private static void Count(Dictionary<string, int> into, string kind) => into[kind] = into.TryGetValue(kind, out int n) ? n + 1 : 1;

    private static string Describe(Dictionary<string, int> counts) =>
        counts.Count == 0 ? "无" : string.Join(NeoModLoader.General.LM.Get("list_separator"), counts.OrderByDescending(pair => pair.Value).Select(pair => $"{pair.Key} {pair.Value}"));

    #endregion
}
