using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 城主按人认(2026-12-02 朝堂人物纯数据化第 7 期第 4 步，见 Docs/virtual-people-phase7-2026-12-01.md)：
// 纯净地图下(古战接管的城除外)城主就是城官职的任上者，多是没有实体的纯数据人，原版 City.leader 留空；
// 有小人的模式照旧是原版城主实体。取城主走这里：
//   LeaderPerson：城主这个人(原版城主实体优先，其次城官职任上者)——读名字、判身份、按人算数用它；
//   LeaderBody：城主眼下有实体才有(原版城主、为办事落成的人)；要城主本人去立国、即位、问罪的，先 PersonRef.Take 落成，没办成 Release 并回；
//   CityOf：人物 → 他做城主的那座城(PersonView.IsCityLeader 用它)
public static class CityLeaders
{
    // 这座城的城主是纯数据的(城官职任上者，不设原版 City.leader)
    public static bool DataMode(City city) =>
        PureMapMode.Enabled && city?.data != null && !AncientWarfareCompatibility.OwnsObject(city);

    // 城主这个人：原版城主实体优先(有小人的模式、读档还没转换的旧档)，其次城官职上任着的人(纯净地图)
    public static PersonView LeaderPerson(this City city)
    {
        if (city?.data == null || city.isRekt()) return default;
        Actor body = city.leader;
        if (body?.data != null && !body.isRekt() && body.isAlive()) return PersonView.Of(body);
        if (!DataMode(city)) return default;
        // 转了中立的城没有城主(转中立时已卸任，见 NoCommonersPatch.BeforeTurnCityToNeutral；这里再挡一道，口径同 CityOf)
        if (city.kingdom == null || city.kingdom.wild) return default;
        OfficeObject office = city.GetOffice();
        if (office == null || office.actor_id <= 0) return default;
        PersonView holder = office.GetHolder();
        if (!holder.Exists || !holder.Alive || Stale(office, holder)) return default;
        return holder;
    }

    // 官职上还记着他、他却已不在这个位子上(当了君主、调任别的官时旧官职没清掉记着的编号)：不算城主
    private static bool Stale(OfficeObject office, PersonView holder)
    {
        Actor body = holder.Body;
        if (body == null) return false;
        return body.isKing() || body.GetOffice() != office;
    }

    public static bool HasLeaderPerson(this City city) => city.LeaderPerson().Exists;

    // 城主眼下的实体：原版城主实体，或纯数据城主为办事刚落成的实体；纯数据城主为空
    public static Actor LeaderBody(this City city) => city.LeaderPerson().Body;

    // 人物 → 他做城主的城：原版城主实体看 City.leader；纯净地图下看他任着的官位是不是哪座城的城官职
    public static City CityOf(PersonView person)
    {
        if (!person.Exists || !person.Alive) return null;
        Actor body = person.Body;
        if (body != null && body.isCityLeader()) return body.city;
        if (!PureMapMode.Enabled) return null;
        long id = person.Id;
        if (id <= 0) return null;
        ActorExtension.ActorExtraData data = PersonExtras.Get(id);
        if (data == null || !data.is_on_office || data.OfficeId <= 0) return null;
        if (!OfficeManager.Offices.TryGetValue(data.OfficeId, out OfficeObject office) || office == null ||
            office.actor_id != id || !office.is_local || office.meta_object is not City city) return null;
        return DataMode(city) && city.kingdom != null && !city.kingdom.wild && city.GetOffice() == office ? city : null;
    }

    public static City CityOf(Actor actor) => actor == null ? null : CityOf(PersonView.Of(actor));

    // 城官职(没有就按政体新设)，挂回所属的城(meta_object 不进存档)
    public static OfficeObject Seat(City city)
    {
        if (city?.data == null || city.isRekt()) return null;
        OfficeObject office = city.GetOffice();
        if (office == null)
        {
            city.InitialRegime();
            office = city.GetOffice();
        }
        if (office == null) return null;
        office.meta_object = city;
        office.is_local = true;
        return office;
    }

    // 读档后各城的城官职当场挂回(以前要等城市行为检查挂回，挂回前分不清城官职与国官职，纯数据城主按人认不出)
    public static void ReattachOffices()
    {
        if (World.world?.cities == null) return;
        foreach (City city in World.world.cities)
        {
            if (city?.data == null || city.isRekt()) continue;
            OfficeObject office = city.GetOffice();
            if (office == null) continue;
            office.meta_object = city;
            office.is_local = true;
        }
    }

    // 城主补位(纯净地图，每城每秒至多一次，见 CityPopulationSystem.EnsureLeader)：按 7.1 的按人选官挑(世家、科举、宗室、本城人)，
    // 都没有就从本城人口记一位新人入谱(OfficeSelector.SelectPerson)，不生成实体
    public static void Fill(City city)
    {
        OfficeObject office = Seat(city);
        if (office == null || city.kingdom == null) return;
        // 记着的人已不在这个位子上(见 Stale)：只清编号，不走卸任(卸任会连他现在的官位一起摘)
        if (office.actor_id > 0)
        {
            PersonView holder = office.GetHolder();
            if (holder.Exists && Stale(office, holder)) office.actor_id = -1L;
        }
        office.Select(city.kingdom, "城市");
        DismissSoldier(city, office);
    }

    // 城主不由军人兼任(同有小人模式的三道闸：setLeader 选中士兵换文官、补位选中征召兵卸任另补、月度并入时士兵兼任的卸任)：
    // 纯净地图下选官先看地图上现成的人，地图上剩下的实体里有统领、交战时的征召兵；他当了城主既在军中又挂着城，也不会并回
    private static bool Soldier(Actor actor) =>
        CityPopulationSystem.AbstractPopulationEnabled && actor != null && CityPopulationSystem.IsSoldier(actor);

    // 任上的是军人实体：卸任(下一轮补位另选，选官那边也不再挑军人，见 OfficeSelector.SelectPerson)
    public static void DismissSoldier(City city, OfficeObject office = null)
    {
        office ??= city?.GetOffice();
        if (office == null || office.actor_id <= 0 || !DataMode(city)) return;
        Actor body = World.world?.units?.get(office.actor_id);
        if (body?.data == null || body.isRekt() || !body.isAlive() || !Soldier(body)) return;
        if (body.GetOffice() == office && !body.isKing()) Vacate(city);
    }

    // 纯净地图下各处要把某个实体设为城主(原版 setLeader 的调用，见 CityPatch.setLeader)：改成城官职任上这个人，不设原版 City.leader
    public static void Appoint(City city, Actor actor)
    {
        if (actor?.data == null || actor.isRekt() || !actor.isAlive()) return;
        OfficeObject office = Seat(city);
        if (office == null) return;
        // 军人不兼任城主(有小人模式是换成从人口里生成的文官，见 NoCommonersPatch.BeforeSetLeader)：不任他，位子空着就按人另补
        if (Soldier(actor))
        {
            if (city.kingdom != null && !city.kingdom.wild && !city.HasLeaderPerson()) Fill(city);
            return;
        }
        if (office.actor_id == actor.getID() && actor.IsOnOffice())
        {
            if (actor.city != city) actor.joinCity(city);
            return;
        }
        office.SetActor(actor);
    }

    // 城主卸任(纯净地图下的 removeLeader，见 CityPatch.removeLeader)：城官职出缺、记入历任
    public static void Vacate(City city)
    {
        OfficeObject office = city?.GetOffice();
        if (office == null || office.actor_id <= 0) return;
        // 记着的人已不在这个位子上(见 Stale：当了君主、调任别的官时旧官职没清掉编号)：只清编号。
        // 走卸任会把他现在的官位一起摘掉(EndOffice、加"officerLeave"、生平多记一条离任)
        PersonView holder = office.GetHolder();
        if (holder.Exists && Stale(office, holder))
        {
            office.actor_id = -1L;
            return;
        }
        Actor body = World.world?.units?.get(office.actor_id);
        if (body?.data != null && !body.isRekt())
        {
            // 任上者按人认不出的实体(未成年等，GetHolder 为空)同样先看他是不是还在这个位子上
            if (body.isKing() || body.GetOffice() != office)
            {
                office.actor_id = -1L;
                return;
            }
            OfficeIdentity identity = body.HasOfficeIdentity() ? body.GetIdentity() : null;
            body.EndOffice();
            if (identity != null && identity.GetOfficeId() == office.OfficeID) identity.RemoveOffice();
            else office.RemoveActor();
            return;
        }
        office.ReleaseVirtualHolder();
        if (office.actor_id > 0) office.RemoveActor();
    }

    #region 旧档转换(读档时一次)

    private static bool _convertPending;
    private static string _convertRoot;

    // 读档末尾(DataManager.LoadAll)记下：世界读完后头一帧把原版城主实体转成纯数据城主
    public static void ScheduleConversion(string loadRootPath)
    {
        _convertPending = PureMapMode.Enabled;
        _convertRoot = loadRootPath;
    }

    // 每帧(ModClass.Update)：读完档才转，只转一次
    public static void TickConversion()
    {
        if (!_convertPending) return;
        if (World.world?.cities == null || !Config.game_loaded || SmoothLoader.isLoading()) return;
        ConvertNow();
    }

    // 当场转(游戏与独立核心都由 TickConversion 在读完档后调：核心每一步也调 ModClass.Update)
    public static void ConvertNow()
    {
        _convertPending = false;
        if (!PureMapMode.Enabled || World.world?.cities == null) return;
        try
        {
            Convert();
        }
        catch (Exception exception)
        {
            LogService.LogError($"[EmpireCraft] 城主转纯数据失败: {exception}");
        }
    }

    // 原版城主实体转成纯数据城主(2026-12-02 用户定"读档时并回成纯数据")：城官职挂上他(编号不变、照旧在任)，
    // 清掉原版 City.leader 与存档里的 leaderID(不经 removeLeader，那会卸任)，职业改回平民(原版 removeLeader 不改，
    // 留着城主职业会接着改城市文化、插旗扩张)，再并回人口；名将名臣、谋划里的、剧本有戏的照旧留在地图上(在任不变)。
    // 有要转的才先把这份存档整个目录备份一份
    private static void Convert()
    {
        var targets = new List<(City city, Actor leader)>();
        foreach (City city in World.world.cities.ToList())
        {
            if (!DataMode(city) || city.isRekt() || city.kingdom == null || city.kingdom.wild) continue;
            Actor leader = city.leader;
            if (leader?.data == null || leader.isRekt() || !leader.isAlive())
            {
                city.leader = null;
                city.data.leaderID = -1L;
                continue;
            }
            targets.Add((city, leader));
        }
        if (targets.Count == 0) return;
        Backup(_convertRoot);
        int folded = 0, kept = 0, vacant = 0, royal = 0;
        foreach ((City city, Actor leader) in targets)
        {
            try
            {
                OfficeObject office = Seat(city);
                city.leader = null;
                city.data.leaderID = -1L;
                // 坏档：城主恰是本国君主——只清城主字段，不改他的职业、不把城官职挂给他(会挤掉他的君位官职)，城主另补
                if (leader.isKing())
                {
                    royal++;
                    continue;
                }
                leader.setProfession(UnitProfession.Unit);
                if (office == null) continue;
                if (office.actor_id != leader.getID() || !leader.IsOnOffice()) office.SetActor(leader);
                if (!leader.IsOnOffice())
                {
                    vacant++;
                    continue;
                }
                if (StaysOnMap(leader))
                {
                    kept++;
                    continue;
                }
                // 并回人口要有族谱身份才留得住人(没有族谱的并回就只是人口里的一个数，城主之位随即出缺)：先补身份，补不上的留在地图上
                if (leader.GetPersonalIdentity() == null) leader.CheckSpecificClan();
                if (leader.GetPersonalIdentity() == null)
                {
                    kept++;
                    continue;
                }
                VirtualGenealogySystem.Unrealize(leader);
                if (leader.isAlive() && !leader.isRekt()) kept++;
                else folded++;
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft] 城主转纯数据跳过 {city.data?.name}: {exception.Message}");
            }
        }
        LogService.LogInfo($"[EmpireCraft] 城主转纯数据：{targets.Count} 座城，并回人口 {folded} 人，留在地图上 {kept} 人，任不上另补 {vacant} 人，城主是君主另补 {royal} 人");
    }

    // 转换时不并回的城主：名将名臣、权臣、君主的父母配偶这类要角(PersonRef.Keeps)、模组谋划还要他实体的、收藏的、剧本有戏的
    private static bool StaysOnMap(Actor actor) =>
        actor.isKing() || PersonRef.Keeps(actor) || DecisionSystem.PinsBody(actor) || actor.isFavorite() ||
        EmpireCraft.Scripts.GeneralSystems.WorldMap.ScenarioEventSystem.IsScripted(actor);

    // 转换前备份整份存档(存档目录整个复制到 EmpireCraftBackups 下，不放进存档目录里，免得原版当成一格存档)
    private static void Backup(string root)
    {
#if !EC_SERVER
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
        try
        {
            string name = Path.GetFileName(root.TrimEnd('/', '\\'));
            // 同一份存档只备一次：按存档文件最后写入的时间认(转换后没存档就退出的，下回读的还是这份旧档，不再整目录复制一遍；
            // 存过了时间就变，换了世界存进同一格的也分得开)
            DateTime stamp = DateTime.MinValue;
            foreach (string file in Directory.GetFiles(root))
            {
                DateTime written = File.GetLastWriteTime(file);
                if (written > stamp) stamp = written;
            }
            string target = Path.Combine(UnityEngine.Application.persistentDataPath, "EmpireCraftBackups",
                $"{name}_城主转换前_{stamp:yyyyMMdd_HHmmss}");
            if (Directory.Exists(target))
            {
                LogService.LogInfo($"[EmpireCraft] 城主转纯数据前这份存档已备份过: {target}");
                return;
            }
            CopyDirectory(root, target);
            LogService.LogInfo($"[EmpireCraft] 城主转纯数据前已备份存档: {target}");
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 城主转纯数据前备份存档失败(照常转换): {exception.Message}");
        }
#endif
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        foreach (string directory in Directory.GetDirectories(source))
            CopyDirectory(directory, Path.Combine(target, Path.GetFileName(directory)));
    }

    #endregion
}
