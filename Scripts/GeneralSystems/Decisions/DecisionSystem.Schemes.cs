using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;

namespace EmpireCraft.Scripts.GeneralSystems.Decisions;

// 谋划框架(2026-12-02，朝堂人物纯数据化第 7 期第 2 步；方案见 Docs/virtual-people-phase7-2026-12-01.md「7.2 谋划」)：
//   · 谋划按人记(DecisionCase：发起人人物编号与身份、国、城、目标、进度、工期、附议的人)，不再靠原版 Plot；
//   · 定义仍挂在同名 PlotAsset 上(图标、名字、工期 progress_needed、门槛 min_*、花费 money_cost、世界法则 requires_*、
//     谁能发起 can_be_done_by_*、天平收不收 is_basic_plot、目标存活检查 check_target_*)，条件与结果改收上下文(SchemeContext，见 SchemeDef)；
//   · 有实体的发起人身上照旧挂一块原版谋划牌子(地图图标、人物谋划页照常显示)，只为显示，以模组数据为准；没实体的不挂。
// 这个文件：身份、上下文、定义的类型，索引(发起人→谋划、目标人→谋划、牌子→谋划)与查询(Schemes)。推进与发起见 DecisionSystem.cs。

// 谋划的发起身份(一人可兼几样：君主又是族长、派系首领)。DecisionCase.role 记发起时用的那一样(别处点名发起、不在这几样里的为 None)
[Flags]
public enum SchemeRole
{
    None = 0,
    King = 1,
    CityLeader = 2,
    // 原版族长(天平的发起人名单收各族族长)
    ClanChief = 4,
    // 族人(定义的 can_be_done_by_clan_member；没有实体的看有没有族谱身份)
    ClanMember = 8,
    // 有官身的人(定义的 can_be_done_by_leader 也收，同 PlotAssetPatch.canBeDoneByRole 的 isOfficer)
    Official = 16,
    // 权臣(CourtSystem.MinisterPerson)
    Minister = 32,
    // 派系首领(FixedFaction.GetLeaderPerson)
    FactionLeader = 64,
    // 统帅(军团统领，含挂名的，见 CorpsSystem.IsGeneral)
    Commander = 128,
    // 宗室：本朝君主的族人(见 PrinceStruggleSystem.Plots)
    Royal = 256,
    All = King | CityLeader | ClanChief | ClanMember | Official | Minister | FactionLeader | Commander | Royal
}

// 上下文版的谋划定义(DecisionSystem.Define 挂到同名 PlotAsset 上)。
// 委托都在主线程调，读活的世界；ctx.Person 可能没有实体(纯净地图下的权臣、派系首领、挂名统领)，要实体的只在 Execute 里落成，
// 没办成并回(PersonRef.Take / Release，或 Empire.TakePowerfulMinister 这类现成的)。
public sealed class SchemeDef
{
    // PlotAsset 的 can_be_done_by_* 之外还能发起的身份(权臣、派系首领、统帅)；有定义列了这几样，天平的发起人名单就收这几样的人
    public SchemeRole Roles;

    // 可否发起：天平验条件、可议之事、亲自发起、点名发起(check 为真时)都调。可顺手把挑好的目标写进 ctx(Target*)，发起时沿用
    public Func<SchemeContext, bool> Possible;

    // 发起那一刻(可空)：挑目标写进 ctx，返回 false 不发起；为空时沿用 Possible 写进 ctx 的目标(点名发起不验 Possible 时就没有目标)
    public Func<SchemeContext, bool> Begin;

    // 每月复核还该不该办(可空 = 一直办)；目标在不在另按 PlotAsset.check_target_* 查过了
    public Func<SchemeContext, bool> Continue;

    // 办满时的结果：返回 true = 办成(记"新近办过"、办成数)，false = 没办成(算作罢)
    public Func<SchemeContext, bool> Execute;

    // 办成之后(可空，同原版 post_action)
    public Action<SchemeContext> After;

    // 能对哪几国办(可空 = 对象由定义自己挑)：亲自发起时可以从里头点一国，点的那国先写进 ctx.TargetKingdom，
    // Possible、Begin 见到它还合适就照用(见 SchemeContext.Aimed)，不合适再自己挑
    public Func<SchemeContext, IEnumerable<Kingdom>> Aims;

    // 要点一个人的(夺位拥立谁、立谁为储，见 PrinceStruggleSystem.Plots)：有它的只由人亲自发起，天平自己过秤时不列；
    // 可选的每人各列一条(见 AdviseFor)，点的那人写进 ctx.TargetPerson。PersonNote 是名字后头的一小截(胜算、年纪)
    public Func<SchemeContext, IEnumerable<PersonView>> People;
    public Func<SchemeContext, PersonView, string> PersonNote;

    // 上帝强令时可否(可空 = 同 Possible)；原版谋划窗口的强令走 PlotAsset.check_can_be_forced，已转到这里
    public Func<SchemeContext, bool> Forcible;
}

// 谋划的上下文：发起人(人物视图，可没有实体)、身份、国、城、目标、当前谋划。每次调定义现建一个，目标改了引擎写回谋划数据
public sealed class SchemeContext
{
    public PlotAsset Asset;
    public SchemeDef Def;
    // 当前谋划(验发起条件时为空)
    public DecisionCase Case;
    public PersonView Person;
    public SchemeRole Role;
    // 发起人的国(没有实体的在任官员按官职所属，见 FactionPeople.KingdomOf)、所在城
    public Kingdom Realm;
    public City City;
    // 上帝强令/别处点名强行发起的
    public bool Forced;

    public Kingdom TargetKingdom;
    public City TargetCity;
    public War TargetWar;
    public Alliance TargetAlliance;
    public PersonView TargetPerson;
    // 谋划的名字(牌子上显示；empire_plots 这类按名字认是哪件诉求的)：Begin 里起了就记进谋划
    public string Label;

    public string Id => Asset?.id;
    public Actor Body => Person.Body;
    public Actor TargetBody => TargetPerson.Body;

    // 发起人所属的帝国(没有实体的在任官员按官职所属，见 FactionPeople.EmpireOf)
    public Empire Empire => FactionPeople.EmpireOf(Person) ?? Realm?.GetEmpire();

    // 发起人是本国之主(以前的 actor.kingdom.king == actor)
    // 按人认：原版 king 实体，或君主改纯数据的国里国官职的任上者(见 KingdomRulers)
    public bool RulesRealm => Realm?.data != null && !Realm.isRekt() && KingdomRulers.IsRulerOf(Person, Realm);

    // 对象：已经写好的那国还合适就照用，不然现找一国写进去
    public Kingdom Aimed(Func<Kingdom, bool> fits, Func<Kingdom> find)
    {
        if (TargetKingdom?.data != null && !TargetKingdom.isRekt() && fits(TargetKingdom)) return TargetKingdom;
        return TargetKingdom = find();
    }

    public bool Is(SchemeRole role) => (Role & role) != 0;

    // Begin 里发现已有人在办同一件事、附议进了那件(见 Join)：点名发起(DecisionSystem.Start)把那件交回给调用方
    public DecisionCase Joined;

    // 附议别人在办的那件：记进那件的附议名单，Begin 随后返回 false(不另起)
    public void Join(DecisionCase other)
    {
        if (other == null) return;
        DecisionSystem.AddSupporter(other, Person);
        Joined = other;
    }

    internal void Read(DecisionCase item)
    {
        TargetKingdom = item.kingdom >= 0 ? World.world.kingdoms.get(item.kingdom) : null;
        TargetCity = item.city >= 0 ? World.world.cities.get(item.city) : null;
        TargetWar = item.war >= 0 ? World.world.wars.get(item.war) : null;
        TargetAlliance = item.alliance >= 0 ? World.world.alliances.get(item.alliance) : null;
        TargetPerson = item.actor > 0 ? PersonView.Of(item.actor, -1L) : default;
        Label = item.label;
    }

    // 牌子上的目标(直接立了牌子、没走发起的旧代码，如谕令探针)
    internal void Read(Plot plot)
    {
        TargetKingdom = plot.target_kingdom;
        TargetCity = plot.target_city;
        TargetWar = plot.target_war;
        TargetAlliance = plot.target_alliance;
        TargetPerson = PersonView.Of(plot.target_actor);
    }

    internal void Write(DecisionCase item)
    {
        item.kingdom = TargetKingdom?.data?.id ?? -1L;
        item.city = TargetCity?.data?.id ?? -1L;
        item.war = TargetWar?.data?.id ?? -1L;
        item.alliance = TargetAlliance?.data?.id ?? -1L;
        if (!string.IsNullOrEmpty(Label)) item.label = Label;
        long actor =TargetPerson.Exists && TargetPerson.Id > 0 ? TargetPerson.Id : -1L;
        if (actor == item.actor) return;
        item.actor = actor;
        DecisionSystem.TargetsChanged();
    }
}

public static partial class DecisionSystem
{
    // 上下文版的定义(按谋划编号)
    private static readonly Dictionary<string, SchemeDef> SchemeDefs = new();
    // 索引：牌子编号→谋划、发起人人物编号→谋划(一人同时只办一件)、目标人人物编号→谋划(按需重建)
    private static readonly Dictionary<long, DecisionCase> ByPlot = new();
    private static readonly Dictionary<long, DecisionCase> ByInitiator = new();
    // 目标人、附议人索引整张换(不就地改)：并回人口的名人判定也查它
    private static Dictionary<long, List<DecisionCase>> ByTarget = new();
    private static Dictionary<long, List<DecisionCase>> BySupporter = new();
    // 刚经原版 newPlot 立项的(调用方立完牌子才写目标、改名)：下回查询前从牌子上抄一遍
    private static readonly List<DecisionCase> Fresh = new();
    private static readonly List<DecisionCase> NoCases = new(0);
    private static bool _targetsDirty = true;
    private static long _nextId = 1;
    private static bool _attaching;

    // 权臣、派系首领、统帅随朝廷、派系、军走：办着时不看所在国变没变(换国作罢只管别的身份)
    private const SchemeRole Roving = SchemeRole.Minister | SchemeRole.FactionLeader | SchemeRole.Commander;
    // 发起身份的先后(一人兼几样时记哪一样)
    private static readonly SchemeRole[] RoleOrder =
    {
        SchemeRole.King, SchemeRole.CityLeader, SchemeRole.Minister, SchemeRole.FactionLeader, SchemeRole.Commander,
        SchemeRole.Official, SchemeRole.Royal, SchemeRole.ClanChief, SchemeRole.ClanMember
    };

    // ───────── 定义 ─────────
    // 把上下文版定义挂到 PlotAsset 上(EmpireCraftPlotsAddition 等在 plots_library.add 之后调)。
    // PlotAsset 上的 Actor 版委托换成转到上下文版的桥(原版谋划窗口、谕令探针、还直接调 PlotAsset 委托的旧代码照常用)
    public static void Define(PlotAsset asset, SchemeDef scheme)
    {
        if (asset?.id == null || scheme == null) return;
        SchemeDefs[asset.id] = scheme;
        _defInfosStale = true;
        asset.check_is_possible = actor => Bridge(actor, asset, scheme, false, ctx => scheme.Possible == null || scheme.Possible(ctx));
        asset.check_can_be_forced = actor => Bridge(actor, asset, scheme, false, ctx =>
        {
            Func<SchemeContext, bool> check = scheme.Forcible ?? scheme.Possible;
            return check == null || check(ctx);
        });
        asset.check_should_continue = actor => Bridge(actor, asset, scheme, true, ctx => scheme.Continue == null || scheme.Continue(ctx));
        asset.try_to_start_advanced = (actor, plotAsset, forced) =>
        {
            PersonView person = PersonView.Of(actor);
            // 上帝强令(原版谋划窗口先 cancelPlot 再发起)：此人牌子已被摘的那件先了结，不然它还占着"在忙"
            if (forced) ReapUnplated(person);
            return Start(person, plotAsset?.id ?? asset.id, forced) != null;
        };
        asset.action = actor => Bridge(actor, asset, scheme, true, scheme.Execute);
        asset.post_action = scheme.After == null
            ? null
            : actor =>
            {
                SchemeContext ctx = BridgeContext(actor, asset, scheme, true);
                if (ctx == null) return false;
                scheme.After(ctx);
                return true;
            };
    }

    public static void Define(string id, SchemeDef scheme) => Define(AssetManager.plots_library?.get(id), scheme);

    public static SchemeDef SchemeOf(string id) => id != null && SchemeDefs.TryGetValue(id, out SchemeDef scheme) ? scheme : null;
    public static SchemeDef SchemeOf(PlotAsset asset) => SchemeOf(asset?.id);

    // 桥：按实体建上下文调上下文版。验发起条件的(withCase 为假)不带在办的那件，免得改了它的目标；复核、结果带上，目标改了写回
    private static bool Bridge(Actor actor, PlotAsset asset, SchemeDef scheme, bool withCase, Func<SchemeContext, bool> call)
    {
        SchemeContext ctx = BridgeContext(actor, asset, scheme, withCase);
        if (ctx == null || call == null) return false;
        bool result = call(ctx);
        if (ctx.Case != null) ctx.Write(ctx.Case);
        return result;
    }

    private static SchemeContext BridgeContext(Actor actor, PlotAsset asset, SchemeDef scheme, bool withCase)
    {
        PersonView person = PersonView.Of(actor);
        if (!person.Alive) return null;
        SyncFresh();
        DecisionCase item = withCase && ByInitiator.TryGetValue(person.Id, out DecisionCase mine) && mine.def == asset.id ? mine : null;
        SchemeRole role = item?.role ?? PrimaryRole(person, AllowedRoles(asset));
        SchemeContext ctx = NewContext(person, asset, scheme, role, item, item?.forced ?? false);
        // 没有记录(直接立了牌子又直接调的，如谕令探针)：目标读牌子
        if (withCase && item == null && actor.plot?.data != null && actor.plot.getAsset() == asset) ctx.Read(actor.plot);
        return ctx;
    }

    private static SchemeContext NewContext(PersonView person, PlotAsset asset, SchemeDef scheme, SchemeRole role, DecisionCase item, bool forced)
    {
        var ctx = new SchemeContext
        {
            Asset = asset, Def = scheme, Person = person, Role = role, Case = item, Forced = forced,
            Realm = RealmOf(person), City = person.City
        };
        if (item != null) ctx.Read(item);
        return ctx;
    }

    // ───────── 身份 ─────────
    // 定义允许的发起身份：PlotAsset 的 can_be_done_by_*(同 PlotAssetPatch.canBeDoneByRole)加上下文版定义的 Roles
    public static SchemeRole AllowedRoles(PlotAsset asset)
    {
        if (asset == null) return SchemeRole.None;
        SchemeRole roles = SchemeOf(asset)?.Roles ?? SchemeRole.None;
        if (asset.can_be_done_by_king) roles |= SchemeRole.King;
        if (asset.can_be_done_by_leader) roles |= SchemeRole.CityLeader | SchemeRole.Official;
        if (asset.can_be_done_by_clan_member) roles |= SchemeRole.ClanMember | SchemeRole.ClanChief;
        // 同 PlotAssetPatch：派系首领插手地方由派系首领办
        if (asset.id == "faction_leader_influence_local_kingdom") roles |= SchemeRole.FactionLeader;
        return roles;
    }

    // 这人眼下兼着哪几样身份(只查 wanted 里的几样；权臣、派系首领、统帅要多查几张表，用不着别查)
    public static SchemeRole RolesOf(PersonView person, SchemeRole wanted = SchemeRole.All)
    {
        if (!person.Alive || wanted == SchemeRole.None || World.world == null) return SchemeRole.None;
        SchemeRole roles = SchemeRole.None;
        Actor body = person.Body;
        long id = person.Id;
        // 君主：原版 king 实体，或君主改纯数据的国里国官职的任上者(没有实体也认，见 KingdomRulers)
        if ((wanted & SchemeRole.King) != 0 && (person.IsKing ||
                body == null && person.Kingdom?.king?.data != null && person.Kingdom.king.data.id == id))
            roles |= SchemeRole.King;
        // 城主：原版城主实体，或纯净地图下城官职的任上者(多是纯数据人，落成了原版 City.leader 也是空的，见 CityLeaders)
        if ((wanted & SchemeRole.CityLeader) != 0 && person.IsCityLeader)
            roles |= SchemeRole.CityLeader;
        if ((wanted & SchemeRole.ClanChief) != 0 && body != null && body.clan != null && body.clan.getChief() == body)
            roles |= SchemeRole.ClanChief;
        if ((wanted & SchemeRole.ClanMember) != 0 && (body != null ? body.hasClan() : person.Identity != null))
            roles |= SchemeRole.ClanMember;
        if ((wanted & SchemeRole.Official) != 0 && ActorExtension.IsOfficer(person))
            roles |= SchemeRole.Official;
        if ((wanted & SchemeRole.Minister) != 0)
        {
            Empire empire = FactionPeople.EmpireOf(person);
            if (empire?.data != null && empire.data.powerful_minister_id == id && CourtSystem.MinisterPerson(empire).Id == id)
                roles |= SchemeRole.Minister;
        }
        if ((wanted & SchemeRole.FactionLeader) != 0)
        {
            FixedFaction faction = FactionPeople.FactionOf(person);
            if (faction != null && faction.Leader == id && faction.GetLeaderPerson().Id == id) roles |= SchemeRole.FactionLeader;
        }
        if ((wanted & SchemeRole.Commander) != 0 && CorpsSystem.IsGeneral(person)) roles |= SchemeRole.Commander;
        if ((wanted & SchemeRole.Royal) != 0 && FactionPeople.ClanOf(person) is { } house)
        {
            Kingdom realm = FactionPeople.EmpireOf(person)?.CoreKingdom ?? RealmOf(person);
            PersonView ruler = realm?.data == null ? default : realm.RulerPerson();
            if (ruler.Alive && ruler.Id != id && FactionPeople.ClanOf(ruler) == house) roles |= SchemeRole.Royal;
        }
        return roles;
    }

    // 以什么身份办(兼几样时按 RoleOrder 取头一样)；一样也不沾为 None
    public static SchemeRole PrimaryRole(PersonView person, SchemeRole allowed)
    {
        SchemeRole held = RolesOf(person, allowed);
        foreach (SchemeRole role in RoleOrder)
            if ((held & role) != 0) return role;
        return SchemeRole.None;
    }

    // 人的国：有实体的看实体；没有实体的在任官员看官职所属(中枢官算朝廷)，其余看所在城
    public static Kingdom RealmOf(PersonView person)
    {
        if (!person.Alive) return null;
        Kingdom kingdom = FactionPeople.KingdomOf(person);
        return kingdom?.data != null && !kingdom.isRekt() ? kingdom : null;
    }

    // 办着时还够不够格：身故另判；卸任(定义允许的身份一样也不沾了)、换国(权臣、派系首领、统帅不看)作罢。
    // 别处点名发起、本不在常设身份里的(role 为 None，如统帅就地征粮)只看换国
    private static bool StillFit(DecisionCase item, PersonView person, PlotAsset asset)
    {
        Kingdom kingdom = RealmOf(person);
        if (kingdom == null || Isolated(person)) return false;
        bool sameRealm = item.realm < 0 || kingdom.data.id == item.realm;
        if (item.role == SchemeRole.None) return sameRealm;
        SchemeRole held = RolesOf(person, AllowedRoles(asset) | item.role);
        if (held == SchemeRole.None) return false;
        return sameRealm || (held & Roving) != 0;
    }

    // ───────── 索引 ─────────
    private static void Track(DecisionCase item)
    {
        if (item.id < 0) item.id = _nextId++;
        else if (item.id >= _nextId) _nextId = item.id + 1;
        Cases[item.id] = item;
        Queue.Add(item);
        if (item.plot >= 0) ByPlot[item.plot] = item;
        if (item.initiator > 0) ByInitiator[item.initiator] = item;
        _targetsDirty = true;
    }

    private static void Untrack(DecisionCase item)
    {
        if (item == null) return;
        if (Cases.TryGetValue(item.id, out DecisionCase live) && ReferenceEquals(live, item)) Cases.Remove(item.id);
        if (item.plot >= 0 && ByPlot.TryGetValue(item.plot, out DecisionCase byPlot) && ReferenceEquals(byPlot, item)) ByPlot.Remove(item.plot);
        if (ByInitiator.TryGetValue(item.initiator, out DecisionCase mine) && ReferenceEquals(mine, item)) ByInitiator.Remove(item.initiator);
        Fresh.Remove(item);
        _targetsDirty = true;
    }

    private static void SetPlot(DecisionCase item, Plot plot)
    {
        if (item.plot >= 0 && ByPlot.TryGetValue(item.plot, out DecisionCase old) && ReferenceEquals(old, item)) ByPlot.Remove(item.plot);
        item.plot = plot?.data != null ? plot.data.id : -1L;
        if (item.plot >= 0) ByPlot[item.plot] = item;
    }

    internal static void TargetsChanged() => _targetsDirty = true;

    // 挂着的牌子(没挂、已了结、换成别的了为空)
    private static Plot PlotOf(DecisionCase item)
    {
        if (item == null || item.plot < 0 || World.world?.plots == null) return null;
        Plot plot = World.world.plots.get(item.plot);
        return plot?.data != null && plot.isActive() && plot.getAsset()?.id == item.def ? plot : null;
    }

    // 牌子上的目标、名字抄进谋划(旧代码直接 newPlot 立的、读档接上的旧档牌子)
    private static void Pull(DecisionCase item, Plot plot)
    {
        long actor = plot.target_actor?.data != null ? plot.target_actor.data.id : -1L;
        if (actor != item.actor) _targetsDirty = true;
        item.actor = actor;
        item.war = plot.target_war?.data != null ? plot.target_war.data.id : -1L;
        item.kingdom = plot.target_kingdom?.data != null ? plot.target_kingdom.data.id : -1L;
        item.city = plot.target_city?.data != null ? plot.target_city.data.id : -1L;
        item.alliance = plot.target_alliance?.data != null ? plot.target_alliance.data.id : -1L;
        if (!string.IsNullOrEmpty(plot.name)) item.label = plot.name;
    }

    // 谋划的目标、名字写到牌子上(挂牌子、定义改了目标)
    private static void Push(DecisionCase item, Plot plot)
    {
        plot.target_war = item.war >= 0 ? World.world.wars.get(item.war) : null;
        plot.target_kingdom = item.kingdom >= 0 ? World.world.kingdoms.get(item.kingdom) : null;
        plot.target_city = item.city >= 0 ? World.world.cities.get(item.city) : null;
        plot.target_alliance = item.alliance >= 0 ? World.world.alliances.get(item.alliance) : null;
        plot.target_actor = item.actor > 0 ? PersonView.Of(item.actor, -1L).Body : null;
        if (!string.IsNullOrEmpty(item.label) && plot.name != item.label) plot.setName(item.label);
    }

    private static void SyncFresh()
    {
        if (Fresh.Count == 0) return;
        foreach (DecisionCase item in Fresh)
        {
            Plot plot = PlotOf(item);
            if (plot != null) Pull(item, plot);
        }
        Fresh.Clear();
        _targetsDirty = true;
    }

    private static void RebuildTargets()
    {
        SyncFresh();
        if (!_targetsDirty) return;
        _targetsDirty = false;
        var built = new Dictionary<long, List<DecisionCase>>();
        var supporters = new Dictionary<long, List<DecisionCase>>();
        foreach (DecisionCase item in Cases.Values)
        {
            if (item.actor > 0)
            {
                if (!built.TryGetValue(item.actor, out List<DecisionCase> list)) built[item.actor] = list = new List<DecisionCase>(1);
                list.Add(item);
            }
            if (item.supporters == null) continue;
            foreach (long supporter in item.supporters)
            {
                if (supporter <= 0) continue;
                if (!supporters.TryGetValue(supporter, out List<DecisionCase> list)) supporters[supporter] = list = new List<DecisionCase>(1);
                list.Add(item);
            }
        }
        ByTarget = built;
        BySupporter = supporters;
    }

    // 人落成换了编号(见 PersonExtras.Remap)：发起人、目标人、附议的人改记新编号；挂在旧实体上的牌子作废，下回推进时挂到新实体上
    public static void Remap(long previousId, long nowId)
    {
        if (previousId <= 0 || nowId <= 0 || previousId == nowId) return;
        if (ByInitiator.TryGetValue(previousId, out DecisionCase item))
        {
            ByInitiator.Remove(previousId);
            item.initiator = nowId;
            SetPlot(item, null);
            // 新编号上已另有一件(极少：刚落成就被点名发起)：旧的下回推进时作罢(Remap 可能发生在别处遍历谋划的时候，不当场改集合)
            if (ByInitiator.TryGetValue(nowId, out DecisionCase other) && !ReferenceEquals(other, item)) Superseded.Add(item.id);
            else ByInitiator[nowId] = item;
        }
        foreach (DecisionCase each in Cases.Values) Rename(each, previousId, nowId);
        foreach (DecisionCase each in Pending) Rename(each, previousId, nowId);
        if (NextConsider.TryGetValue(previousId, out double due))
        {
            NextConsider.Remove(previousId);
            NextConsider[nowId] = due;
        }
        if (Unfit.TryGetValue(previousId, out double[] unfit))
        {
            Unfit.Remove(previousId);
            Unfit[nowId] = unfit;
        }
    }

    private static void Rename(DecisionCase item, long previousId, long nowId)
    {
        if (item.initiator == previousId) item.initiator = nowId;
        if (item.actor == previousId)
        {
            item.actor = nowId;
            _targetsDirty = true;
        }
        if (item.supporters == null) return;
        for (int i = 0; i < item.supporters.Count; i++)
        {
            if (item.supporters[i] != previousId) continue;
            item.supporters[i] = nowId;
            _targetsDirty = true;
        }
    }

    // ───────── 查询(经 Schemes 给别处用) ─────────
    // sync：先把刚经原版 newPlot 立项的从牌子上抄一遍目标、名字(判在不在忙用不着)
    // 各查询入口都先 EnsureRestored：读档后头一回 Tick 前来查的，也看得到存档里在办的
    internal static DecisionCase OfPerson(long id, bool sync = false)
    {
        EnsureRestored();
        if (sync) SyncFresh();
        return id > 0 && ByInitiator.TryGetValue(id, out DecisionCase item) ? item : null;
    }

    internal static List<DecisionCase> TargetingPerson(long id)
    {
        if (id <= 0) return NoCases;
        EnsureRestored();
        RebuildTargets();
        Dictionary<long, List<DecisionCase>> index = ByTarget;
        return index.TryGetValue(id, out List<DecisionCase> list) ? list : NoCases;
    }

    internal static List<DecisionCase> SupportingPerson(long id)
    {
        if (id <= 0) return NoCases;
        EnsureRestored();
        RebuildTargets();
        Dictionary<long, List<DecisionCase>> index = BySupporter;
        return index.TryGetValue(id, out List<DecisionCase> list) ? list : NoCases;
    }

    internal static IEnumerable<DecisionCase> AllCases()
    {
        EnsureRestored();
        SyncFresh();
        return Cases.Values;
    }

    internal static string LabelOfCase(DecisionCase item)
    {
        EnsureRestored();
        SyncFresh();
        return item?.label;
    }

    internal static DecisionCase CaseById(long id)
    {
        EnsureRestored();
        return Cases.TryGetValue(id, out DecisionCase item) ? item : null;
    }

    internal static DecisionCase CaseOfPlot(Plot plot)
    {
        EnsureRestored();
        return plot?.data != null && ByPlot.TryGetValue(plot.data.id, out DecisionCase item) ? item : null;
    }

    // 结果里还要走原版流程、原版要谋划牌子的(谋叛走原版 startRebellion，读牌子上附议的人)：本人身上挂着这件的牌子就用它；
    // 为这件事刚落成的(没挂过牌子，或牌子随旧实体没了)这时挂一块，目标、名字照谋划数据写上。挂不上(身上另挂着别的)为空
    public static Plot PlateFor(SchemeContext ctx, Actor body)
    {
        if (ctx == null || body?.data == null || body.isRekt()) return null;
        DecisionCase item = ctx.Case;
        if (item == null || !Cases.ContainsKey(item.id))
        {
            // 没有记录(直接立了牌子又直接调的，如谕令探针)：用身上这一项的牌子
            Plot own = body.plot;
            return own?.data != null && own.isActive() && own.getAsset() == ctx.Asset ? own : null;
        }
        ctx.Write(item);
        Plot plot = PlotOf(item);
        if (plot != null && body.plot == plot) return plot;
        plot = Hang(item, PersonView.Of(body), required: true);
        if (plot != null) Show(item, plot, World.world.getCurWorldTime());
        return plot;
    }

    // 并回人口保护：这个实体并回人口会断掉的——身上挂着原版自己的谋划(原版照跑的那几项)。模组谋划没有实体照样办(要实体的结果里才落成)，
    // 纯净地图下不留；有小人的模式凡在模组谋划里(发起或被针对)都留着：牌子、图标要显示
    public static bool PinsBody(Actor actor)
    {
        if (actor?.data == null) return false;
        Plot plot = actor.plot;
        if (plot != null && !Manages(plot.getAsset())) return true;
        if (PureMapMode.Enabled) return false;
        return OfPerson(actor.data.id) != null || PinsTarget(actor);
    }

    // 被针对的那一半(CityPopulationSystem.IsPlotTarget 另看原版自己谋划的目标)：同上，纯净地图下不留
    public static bool PinsTarget(Actor actor)
    {
        if (actor?.data == null || PureMapMode.Enabled) return false;
        return TargetingPerson(actor.data.id).Count > 0;
    }
}

// 谋划的查询(给别处与改定义用)：一人同时只办一件；"在忙"也算上身上挂着的原版自己的谋划(原版照跑的那几项还没换下来)
public static class Schemes
{
    // 这人在办的谋划(没有为空；目标、名字是新近的)
    public static DecisionCase Of(PersonView person) => person.Alive ? DecisionSystem.OfPerson(person.Id, sync: true) : null;
    public static DecisionCase Of(Actor actor) => actor?.data != null ? DecisionSystem.OfPerson(actor.data.id, sync: true) : null;

    // 在忙：在办模组谋划，或身上挂着原版自己的谋划
    public static bool Busy(PersonView person) =>
        person.Alive && (DecisionSystem.OfPerson(person.Id) != null || person.Body?.plot != null && person.Body.plot.isActive());

    public static bool Busy(Actor actor) =>
        actor?.data != null && (DecisionSystem.OfPerson(actor.data.id) != null || actor.plot != null && actor.plot.isActive());

    // 在办某一项
    public static bool Running(PersonView person, string def) => Of(person)?.def is string id && id == def;
    public static bool Running(Actor actor, string def) => Of(actor)?.def is string id && id == def;

    // 在忙什么(谋划的定义编号；原版自己的谋划给原版的编号)，不忙为空(诊断、界面用)
    public static string Doing(PersonView person)
    {
        DecisionCase item = Of(person);
        if (item != null) return item.def;
        Plot plot = person.Body?.plot;
        return plot != null && plot.isActive() ? plot.getAsset()?.id : null;
    }

    // 以这人为目标的谋划(只读，别改)
    public static IReadOnlyList<DecisionCase> Targeting(PersonView person) =>
        person.Exists && person.Id > 0 ? DecisionSystem.TargetingPerson(person.Id) : (IReadOnlyList<DecisionCase>)Array.Empty<DecisionCase>();

    public static bool IsTarget(PersonView person) => Targeting(person).Count > 0;

    // 这人附议的谋划(只读，别改)；Supports：附议的某一项(没有为空)
    public static IReadOnlyList<DecisionCase> Supporting(PersonView person) =>
        person.Exists && person.Id > 0 ? DecisionSystem.SupportingPerson(person.Id) : (IReadOnlyList<DecisionCase>)Array.Empty<DecisionCase>();

    public static DecisionCase Supports(PersonView person, string def)
    {
        foreach (DecisionCase item in Supporting(person))
            if (item.def == def) return item;
        return null;
    }

    // 全部在办的(遍历时别发起、别了结)
    public static IEnumerable<DecisionCase> All() => DecisionSystem.AllCases();

    // 发起人(发起时)属于这个国的
    public static IEnumerable<DecisionCase> In(Kingdom realm)
    {
        if (realm?.data == null) yield break;
        long id = realm.data.id;
        foreach (DecisionCase item in DecisionSystem.AllCases())
            if (item.realm == id) yield return item;
    }

    // 这个国在办的某一项(没有为空)
    public static DecisionCase Find(string def, Kingdom realm)
    {
        if (def == null || realm?.data == null) return null;
        long id = realm.data.id;
        foreach (DecisionCase item in DecisionSystem.AllCases())
            if (item.realm == id && item.def == def) return item;
        return null;
    }

    public static DecisionCase Get(long id) => DecisionSystem.CaseById(id);

    // 牌子对应的谋划(原版谋划窗口、别处拿着 Plot 的)
    public static DecisionCase OfPlot(Plot plot) => DecisionSystem.CaseOfPlot(plot);

    // ───────── 解析谋划里记的编号 ─────────
    public static PersonView Initiator(DecisionCase item) => item != null && item.initiator > 0 ? PersonView.Of(item.initiator, -1L) : default;
    public static PersonView TargetPerson(DecisionCase item) => item != null && item.actor > 0 ? PersonView.Of(item.actor, -1L) : default;
    public static Kingdom Realm(DecisionCase item) => Alive(item != null && item.realm >= 0 ? World.world?.kingdoms?.get(item.realm) : null);
    public static City Home(DecisionCase item) => item != null && item.home >= 0 ? World.world?.cities?.get(item.home) : null;
    public static Kingdom TargetKingdom(DecisionCase item) => Alive(item != null && item.kingdom >= 0 ? World.world?.kingdoms?.get(item.kingdom) : null);
    public static City TargetCity(DecisionCase item) => item != null && item.city >= 0 ? World.world?.cities?.get(item.city) : null;
    public static War TargetWar(DecisionCase item) => item != null && item.war >= 0 ? World.world?.wars?.get(item.war) : null;
    public static Alliance TargetAlliance(DecisionCase item) => item != null && item.alliance >= 0 ? World.world?.alliances?.get(item.alliance) : null;

    // 谋划的名字(牌子上的；empire_plots 这类按名字认是哪件诉求的)，没有为空
    public static string LabelOf(DecisionCase item) => DecisionSystem.LabelOfCase(item);

    private static Kingdom Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() ? kingdom : null;
}
