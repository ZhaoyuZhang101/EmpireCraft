using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 君主按人认(2026-12-02 朝堂人物纯数据化第 7 期第 5 步，见 Docs/virtual-people-phase7-2026-12-01.md「7.5 君主改纯数据」)。
// 仿城主(CityLeaders)：国官职(kingdom.GetOffice())是君主之位，任上者就是君主。
//   · 有小人的模式、古战接管的国：君主还是原版实体 Kingdom.king，国官职跟着它记(即位、离位入口当场写，每轮国类检查再对一遍)，行为照旧；
//   · DataMode 为真的国(纯净地图、非古战)：原版 Kingdom.king 留空，君主 = 国官职任上者，多是没有实体的纯数据人；
//     kingdom.hasKing()、actor.isKing()、kingdom.king 对他一律是假/空——凡是想表达"这国的君主"的地方都要走这里。
// 取法：
//   kingdom.RulerPerson()：君主这个人(原版 king 实体优先，其次国官职任上者)——读名字、判身份、按人算数；
//   kingdom.RulerBody()：君主眼下有实体才有；要君主本人出面办事的用 KingdomRulerSummon.Take 落成、没办成 Release 并回；
//   KingdomRulers.RealmOf(人)：他是哪国的君主(主位，没有为空)；RealmsOf(人)：共主兼领的几国全列出来；
//   PersonView.IsKing 用 RealmOf。
// 任免：Appoint(国, 人)设君主、Vacate(国)君位出缺、Fill(国)空位补人；原版 setKing/removeKing 在 DataMode 下被前缀改走这里(见 KingdomPatch)。
// 即位、离位、身故的后续不再挂在原版方法的补丁上，收成这里的入口(Enthroned / Leaving / Dying+Died)，原版补丁只是调它们
public static class KingdomRulers
{
    #region 开关

    // 这个世界里有没有纯数据君主(反查、扫描先看它，没启用时不白查)：纯净地图就是。各处的双轨都按 DataMode(kingdom) 判；
    // 玩家关了纯净地图读这种档时原版 king 是空的，不会自己"退回"：读档时由反向兜底(Revert)把君位上没有原版 king 的在世之人落成、
    // 设回原版 king，落成不了的那一国才按空位另立
    public static bool Active => PureMapMode.Enabled;

    // 这个国的君主是纯数据的(国官职任上者，不设原版 Kingdom.king)：纯净地图、不是古战接管的国、不是野外势力
    public static bool DataMode(Kingdom kingdom) =>
        Active && kingdom?.data != null && !kingdom.wild && !AncientWarfareCompatibility.OwnsObject(kingdom);

    #endregion

    #region 国 → 君主

    // 君主这个人：原版 king 实体优先(有小人的模式、古战、读档还没转换的旧档)，其次国官职上任着的人(DataMode)。
    // 不调 hasKing()(它见君主已死会当场 removeKing)
    public static PersonView RulerPerson(this Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return default;
        Actor body = kingdom.king;
        if (body?.data != null && !body.isRekt() && body.isAlive()) return PersonView.Of(body);
        if (!DataMode(kingdom)) return default;
        return HolderOf(kingdom.GetOffice());
    }

    // 有没有君主。逐成员国筛的循环里调得多，走快路、不构造人物视图：原版 king 实体在就是有；
    // 没启用纯数据君主的到此为止；DataMode 的国君位上没记人就是没有，记着人才按人认一遍(幼主、兼领、调任没清的，见 HolderOf)
    public static bool HasRulerPerson(this Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return false;
        Actor body = kingdom.king;
        if (body?.data != null && !body.isRekt() && body.isAlive()) return true;
        if (!DataMode(kingdom)) return false;
        OfficeObject office = kingdom.GetOffice();
        return office != null && office.actor_id > 0 && HolderOf(office).Exists;
    }

    // 在位君主的宗族(便宜的取法，给逐国每帧扫一遍的地方用，如"执政宗族永不销户")：原版 king 实体照实体；
    // DataMode 的国君位上记着人，就照本国宗族——即位入口写下的正是君主的宗族(见 Enthroned)。空位为空
    public static SpecificClan HouseOf(Kingdom kingdom)
    {
        if (kingdom?.data == null) return null;
        Actor body = kingdom.king;
        if (body != null) return body.isRekt() ? null : body.GetSpecificClan();
        if (!DataMode(kingdom)) return null;
        OfficeObject office = kingdom.GetOffice();
        return office != null && office.actor_id > 0 ? kingdom.GetSpecificClan() : null;
    }

    // 王族的原版氏族(显示氏族行、氏族旗，判地图上的人是不是王族子弟)。原版记在 royal_clan_id 上，带实体即位时写；
    // 可纯净地图下氏族没有实体成员就被原版回收，记着的号常常指空。指空时照本国宗族(HouseOf)找一个对应它的原版氏族补记上，
    // 没有(族人一个实体都没有)为空。找不到的隔一阵才再找(铭牌每帧都问)
    private static readonly Dictionary<long, double> _royalClanRetry = new();

    public static Clan RoyalClanOf(Kingdom kingdom)
    {
        if (kingdom?.data == null || World.world?.clans == null) return null;
        long recorded = kingdom.data.royal_clan_id;
        Clan clan = recorded > 0 ? World.world.clans.get(recorded) : null;
        if (clan?.data != null && !clan.isRekt()) return clan;
        if (!DataMode(kingdom)) return null;
        double now = World.world.getCurWorldTime();
        if (_royalClanRetry.TryGetValue(kingdom.data.id, out double next) && now < next && now >= next - 10d) return null;
        SpecificClan house = HouseOf(kingdom);
        if (house != null)
            foreach (Clan candidate in World.world.clans.list)
                if (candidate?.data != null && !candidate.isRekt() && candidate.GetSpecificClan() == house)
                {
                    kingdom.data.royal_clan_id = candidate.data.id;
                    _royalClanRetry.Remove(kingdom.data.id);
                    return candidate;
                }
        _royalClanRetry[kingdom.data.id] = now + 10d;
        return null;
    }

    // 君主眼下的实体：原版 king，或纯数据君主为办事落成的、读档转换时留在地图上的实体；纯数据君主为空
    public static Actor RulerBody(this Kingdom kingdom) => kingdom.RulerPerson().Body;

    // 君位上记着的人(不管哪种模式；OfficeObject.GetHolder 对君位也走这里)。与普通官职的认法两处不同：
    //   · 幼主也是君主(GetActor 只认成年人)；
    //   · 共主兼领：一个人只有一条"在任"(扩展数据记他的主位)，兼领的那几国的君位上只挂着他的编号——
    //     他的主位也是一条君位、挂的也是他，就认
    public static PersonView HolderOf(OfficeObject office)
    {
        if (office == null || office.actor_id <= 0 || World.world?.units == null) return default;
        long id = office.actor_id;
        Actor body = World.world.units.get(id);
        if (body?.data != null && !body.isRekt() && body.isAlive())
        {
            if (body.IsWarMachine()) return default;
            // 记着的人已调任别的官(不是君位)，这条君位上的编号没清掉：不算(只在纯数据君主启用时查；没启用时官职跟着 king 记，不会留旧人)
            if (Active)
            {
                OfficeObject held = body.IsOnOffice() ? body.GetOffice() : null;
                if (held != null && held != office && held.ThroneRealm == null) return default;
                // 君主改纯数据的国：同 RealmOf 的口径，要"在任"而且任的是君位(这条，或兼领者的主位)。不在任的实体(被别处卸了任、
                // 主位没了)以前这里照认——RulerPerson 说他在位、RealmOf/IsRulerPerson 说不是，不继承、不并回、死了也不走离位。
                // 读档还没转换的旧档(原版 king 还是他，可能没有"在任")照旧认
                if (held == null && office.ThroneRealm is Kingdom realm && DataMode(realm) && realm.king != body) return default;
            }
            return PersonView.Of(body);
        }
        ActorExtension.ActorExtraData extra = PersonExtras.Get(id);
        if (extra == null || !extra.is_on_office) return default;
        if (extra.OfficeId != office.OfficeID && !HoldsThrone(extra.OfficeId, id)) return default;
        PersonView person = PersonView.Of(id, -1L);
        return person.Virtual ? person : default;
    }

    // officeId 这条官职是某国的君位、挂的就是这个人
    private static bool HoldsThrone(long officeId, long personId) =>
        officeId > 0 && OfficeManager.Offices.TryGetValue(officeId, out OfficeObject office) && office != null &&
        office.actor_id == personId && office.ThroneRealm != null;

    #endregion

    #region 人 → 国

    // 他是哪国的君主(主位：原版看 isKing；纯数据君主看他任着的官位是不是哪国的君位)。不是君主为空。
    // 一次字典查找，逐人筛的地方用得起；共主兼领的别国要用 RealmsOf
    public static Kingdom RealmOf(PersonView person)
    {
        if (!person.Exists || !person.Alive) return null;
        Actor body = person.Body;
        if (body != null && body.isKing()) return body.kingdom;
        if (!Active) return null;
        long id = person.Id;
        if (id <= 0) return null;
        ActorExtension.ActorExtraData data = PersonExtras.Get(id);
        if (data == null || !data.is_on_office || data.OfficeId <= 0) return null;
        if (!OfficeManager.Offices.TryGetValue(data.OfficeId, out OfficeObject office) || office == null || office.actor_id != id) return null;
        Kingdom realm = office.ThroneRealm;
        return realm?.data != null && !realm.isRekt() && DataMode(realm) ? realm : null;
    }

    public static Kingdom RealmOf(Actor actor) => actor == null ? null : RealmOf(PersonView.Of(actor));

    public static bool IsRuler(PersonView person) => RealmOf(person) != null;

    // 这个人是不是这国的君主(共主兼领的国也算)
    public static bool IsRulerOf(PersonView person, Kingdom kingdom)
    {
        if (!person.Exists || kingdom?.data == null) return false;
        PersonView ruler = kingdom.RulerPerson();
        return ruler.Exists && ruler.Id > 0 && ruler.Id == person.Id;
    }

    // 他君临的全部国家(共主联盟一人多国；主位排最前)。要把各国扫一遍，别在逐人筛的循环里调——先用 IsRuler/RealmOf 判是不是君主
    public static List<Kingdom> RealmsOf(PersonView person)
    {
        var realms = new List<Kingdom>();
        Kingdom home = RealmOf(person);
        if (home == null || World.world?.kingdoms == null) return realms;
        realms.Add(home);
        Actor body = person.Body;
        long id = person.Id;
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom == home || kingdom.isRekt()) continue;
            if (body != null && kingdom.king == body) realms.Add(kingdom);
            else if (id > 0 && DataMode(kingdom) && kingdom.king == null && kingdom.GetOffice() is OfficeObject office &&
                     office.actor_id == id && HolderOf(office).Id == id) realms.Add(kingdom);
        }
        return realms;
    }

    public static List<Kingdom> RealmsOf(Actor actor) => actor == null ? new List<Kingdom>() : RealmsOf(PersonView.Of(actor));

    // 落成换了编号(PersonExtras.Inherit 只跟他主位那条官职)：兼领的君位上挂的旧编号一并改
    public static void OnRekeyed(long previousId, long nowId)
    {
        if (!Active || previousId <= 0 || nowId <= 0 || previousId == nowId || World.world?.kingdoms == null) return;
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || !DataMode(kingdom)) continue;
            OfficeObject office = kingdom.GetOffice();
            if (office != null && office.actor_id == previousId) office.actor_id = nowId;
        }
        // 帝国层按单位编号记"哪位皇帝"的几处(本朝记录、即位登记、权臣记的皇帝、篡位者)当场跟到新编号：
        // 不然到下个月按族谱身份补认之前，他被当成没登记的新皇帝(见 Empire.OnEmperorRekeyed)
        if (ModClass.EMPIRE_MANAGER != null)
            foreach (Empire empire in ModClass.EMPIRE_MANAGER)
                empire?.OnEmperorRekeyed(previousId, nowId);
        // 各系统存档里按单位编号记着"是哪位君主"的状态(猜忌的是哪位、加冕的是哪位、罪魁、开国之君……)一并跟上
        RulerKeys.Rekeyed(previousId, nowId);
    }

    #endregion

    #region 君位(国官职)

    // 国官职(没有就按政体新设)，挂回所属的国(meta_object 不进存档)
    public static OfficeObject Seat(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return null;
        OfficeObject office = kingdom.GetOffice();
        if (office == null)
        {
            kingdom.InitialRegime();
            office = kingdom.GetOffice();
        }
        if (office == null) return null;
        office.meta_object = kingdom;
        office.is_local = true;
        return office;
    }

    // 读档后各国的国官职当场挂回(以前要等国类检查、王位检查挂回，挂回前认不出哪条是君位，按人认君主的反查用不了)，
    // 君位记着的人照 king 对一遍(旧档里两边各存各的)
    public static void ReattachOffices()
    {
        // 读了档：读完后头一帧查一遍要不要反向兜底(见 Revert)，在那之前对账不清君位(见 Reconcile)
        _revertPending = true;
        if (World.world?.kingdoms == null) return;
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild) continue;
            OfficeObject office = kingdom.GetOffice();
            if (office == null) continue;
            office.meta_object = kingdom;
            office.is_local = true;
            Reconcile(kingdom, office);
        }
    }

    // 每轮国类检查(EmpireCraftKingdomBehCheckKingdomType.SyncOffice)：挂回、对账。返回国官职(没有的当场按政体新设，这一轮先返回空)
    public static OfficeObject Sync(Kingdom kingdom)
    {
        OfficeObject office = kingdom.GetOffice();
        if (office == null)
        {
            kingdom.InitialRegime();
            return null;
        }
        office.meta_object = kingdom;
        office.is_local = true;
        Reconcile(kingdom, office);
        AdoptVanillaKing(kingdom);
        return office;
    }

    // 君位与原版 king 对账。以前是每轮照 king 重写官职(官职只是影子，king 一留空君位就被清掉)；现在：
    //   · DataMode：官职为准，不照 king 改(king 本来就空着；读档还没转换的旧档留给转换)；
    //   · 非 DataMode 的国：king 仍由原版与各处直接 setKing 定，即位、离位入口已当场记到官职上(Enthroned/Leaving)，
    //     这里只是兜底把漏记的补上(clearKingData、中央直接改成继承人的国这类不经入口的)，结果同以前
    private static void Reconcile(Kingdom kingdom, OfficeObject office)
    {
        if (DataMode(kingdom)) return;
        long id = kingdom.king?.id ?? -1L;
        if (office.actor_id == id) return;
        // 读档后的反向兜底还没跑(见 Revert)：原版 king 空着、君位上记着人的先不清——那多半是纯数据君主的档换了模式读进来
        if (id <= 0 && _revertPending) return;
        office.actor_id = id;
    }

    // 在位君主的落脚处(DataMode 的国，王位检查每轮见君主在位时调)：君主得住在本国的城里——他的子女随父记在所在城，各处按"所在城的国"认人。
    // 带着实体立国、受封时没搬过来的，都城沦陷、易主后还记在旧都的(纯数据的人不会自己逃)，这里一并搬回都城。
    // 实体本身不在这里并：以前这里是君主专用的闲置并回，2026-12-03(7.6 收尾)起落成的人都记办事租约，租约过后由月度并入统一并回
    // (君主、城主、官员一样，见 CourtBodies；名下头衔并回前补记族谱身份见 CityPopulationSystem.FoldIntoPopulation)。
    // 有实体的先搬过来，并回时就并进本国都城
    public static void FoldIdle(Kingdom kingdom)
    {
        if (!DataMode(kingdom) || kingdom.king != null) return;
        // 义帝寄居盟主都城
        if (kingdom.IsEmpire() && RighteousEmperor.Active(kingdom.GetEmpire()))
        {
            RighteousEmperor.Attend(kingdom.GetEmpire());
            return;
        }
        // 霸府时局里天子驻在哪、怎么去，由那边管(见 HegemonCourt.Attend)；时局散了、还走在回京路上的，走到了再说
        if (kingdom.IsEmpire() && kingdom.GetEmpire() is Empire court && (HegemonCourt.Active(court) || EmperorTourSystem.OnRoad(court)))
        {
            HegemonCourt.Attend(court);
            return;
        }
        PersonView ruler = kingdom.RulerPerson();
        City capital = kingdom.capital;
        bool home = capital?.data != null && !capital.isRekt() && capital.kingdom == kingdom;
        if (!home || !ruler.Exists || !ruler.Alive || RealmOf(ruler) != kingdom) return;
        Actor body = ruler.Body;
        if (body == null)
        {
            if (ruler.City?.kingdom != kingdom) ruler.MoveTo(capital);
            return;
        }
        if (body.city?.kingdom != kingdom && !CourtBodies.MustStay(body)) body.joinCity(capital);
    }

    // 改制换了国官职(EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus，旧官职已随 SetOffice 删掉)：DataMode 的国把在位的人
    // 原样挪到新官职上——不算换君(不走即位入口)、不过任官门槛(在位的幼主、被禁锢过的照旧在位)。
    // 非 DataMode 的国不用它(那边新官职 SetActor(king)，原版 king 不动)
    public static void Reseat(Kingdom kingdom, PersonView ruler)
    {
        if (!ruler.Exists || !ruler.Alive || !DataMode(kingdom)) return;
        OfficeObject office = Seat(kingdom);
        if (office == null) return;
        long id = ruler.Id;
        Kingdom home = RealmOf(ruler);
        // 兼领的：只挂名(主位在别国，那边的官职没换)
        if (home != null && home != kingdom)
        {
            office.actor_id = id;
            return;
        }
        bool wasQuiet = _quiet;
        _quiet = true;
        try
        {
            if (ruler.Body != null) office.Install(ruler.Body);
            else office.SetPerson(ruler);
        }
        finally
        {
            _quiet = wasQuiet;
        }
        if (office.actor_id > 0 && HolderOf(office).Exists) return;
        // 按人任不上(门槛不过：在押……)：在位的人不因改制丢位子，直接记上
        if (id <= 0) return;
        ActorExtension.ActorExtraData data = PersonExtras.GetOrCreate(id);
        data.OfficeId = office.OfficeID;
        data.is_on_office = true;
        office.actor_id = id;
        office.timestamp = World.world.getCurWorldTime();
    }

    // 空位补人(DataMode 的国，王位检查无人可继时调)：照国官职的选法挑(OfficeSelector，君位仍先挑地图上的实体；
    // 挑中的实体就任后可以并回，见 KingdomRulerSummon.Release)。有君主的不动
    public static void Fill(Kingdom kingdom)
    {
        OfficeObject office = Seat(kingdom);
        if (office == null || kingdom.HasRulerPerson()) return;
        // 记着的人已不在位(见 HolderOf)：只清编号
        if (office.actor_id > 0) office.actor_id = -1L;
        office.Select(kingdom, "国家");
    }

    #region 立国途中的就任

    // 原版立国(KingdomManager.makeNewCivKingdom)一建出国对象就 setKing——这时新国还没有城、没有都城，立国出身
    // (StateModernization.MarkFounding)也还没记。君主是原版实体时无妨(setKing 只是记个引用)；君主改纯数据的国 setKing 改成了
    // Appoint，会当场建国官职、定政体、走整套即位入口，于是：
    //   · 政体在立国出身记下之前就定了(InitialRegime 读 modern_origin)，从共和国分出来的、共和派起事的也成了君主国；
    //   · 新君就任时没有都城可搬，带着的实体并回后住在旧国的城；
    //   · 这一大段都跑在"城已离旧国、还没挂新国"的当口，哪一步抛了错都留下烂摊子。
    // 所以带实体立国的几处(CityPatch.makeOwnKingdom、Empire.SetEnfeoff、剧本搭局)不直接调 makeNewCivKingdom，改走 NewCivRealm：
    // 新国的就任只记下不办；等城挂上、出身记好，再 CompleteFounding(新国, 立国之城)定都、就任。立国没成的 DropFounding。
    // 非 DataMode 的国、读档途中(原版 setKing 照跑)不推迟，CompleteFounding 什么都不做，行为照旧
    private static int _founding;
    private static Actor _founder;
    private static readonly Dictionary<Kingdom, Actor> _awaiting = new();

    // 代替 World.world.kingdoms.makeNewCivKingdom(founder, …)：立国者的就任推迟到 CompleteFounding
    public static Kingdom NewCivRealm(Actor founder, string kingdomAsset = null, bool log = true)
    {
        // 上回没收尾就没了的国(调用方半路抛错)：清掉，不留着引用
        if (_awaiting.Count > 0)
            foreach (Kingdom stale in _awaiting.Keys.Where(realm => realm?.data == null || realm.isRekt()).ToList())
                _awaiting.Remove(stale);
        Actor outer = _founder;
        _founder = founder;
        _founding++;
        try
        {
            return World.world.kingdoms.makeNewCivKingdom(founder, kingdomAsset, log);
        }
        finally
        {
            _founding--;
            _founder = outer;
        }
    }

    // 立国收尾：城已挂上新国、立国出身已记。还没有都城的当场定在立国之城(没有实体的君主要有个落脚处，就任时人搬过去)，
    // 立国者就任(这时才建国官职、定政体、走即位入口)。他原是别国在位之君的，那边先出缺——立国是他改当新国之君，
    // 不是兼领(不然只在新国挂个名，主位还记在旧国，旧国一亡他哪国的君主都不是了)。
    // 没推迟过的(非 DataMode 的国、读档途中、已经收过尾)返回假，什么都不做
    public static bool CompleteFounding(Kingdom kingdom, City seat)
    {
        if (kingdom == null || !_awaiting.TryGetValue(kingdom, out Actor founder)) return false;
        _awaiting.Remove(kingdom);
        if (kingdom.data == null || kingdom.isRekt()) return false;
        if (kingdom.capital == null && seat?.data != null && !seat.isRekt() && seat.kingdom == kingdom) kingdom.setCapital(seat);
        if (founder?.data == null || founder.isRekt() || !founder.isAlive()) return false;
        VacateFormer(PersonView.Of(founder), kingdom);
        return Appoint(kingdom, founder);
    }

    // 立国没成：推迟的就任作废
    public static void DropFounding(Kingdom kingdom)
    {
        if (kingdom != null) _awaiting.Remove(kingdom);
    }

    #endregion

    // 设君主(各处原来的 kingdom.setKing(actor) 改用它)：非 DataMode 的国就是原版 setKing；DataMode 下不设原版 king，国官职任上这个人。
    // 口径同原版 setKing：设谁就是谁，不问能不能出仕(船、万世一系不合血统的照旧拒绝)；已是别国君主的算共主兼领，
    // 这边只挂名、人不搬家(同 PersonalUnionService.CrownInUnion)。返回坐上了没有
    public static bool Appoint(Kingdom kingdom, Actor actor)
    {
        if (kingdom?.data == null || actor?.data == null || actor.isRekt() || !actor.isAlive() || actor.IsWarMachine()) return false;
        if (!DataMode(kingdom))
        {
            kingdom.setKing(actor);
            return kingdom.king == actor;
        }
        // 立国途中(见 NewCivRealm)：新国还没有城、没记立国出身，这时不就任，记下等 CompleteFounding
        if (_founding > 0 && ReferenceEquals(_founder, actor))
        {
            CourtBodies.Lease(actor);
            _awaiting[kingdom] = actor;
            return true;
        }
        Empire empire = kingdom.IsEmpire() ? kingdom.GetEmpire() : null;
        if (!ModClass.IS_CLEAR && ConstitutionalSuccessionSystem.ThroneBound(empire) &&
            !ConstitutionalSuccessionSystem.CanInherit(empire, actor)) return false;
        OfficeObject office = Seat(kingdom);
        if (office == null) return false;
        long id = actor.getID();
        if (office.actor_id == id && HolderOf(office).Id == id) return true;
        // 带实体即位：续上办事租约(纯净地图下复用的现成实体也一样，即位后头几轮王位检查、立国后的头几次结算还要他的实体，见 CourtBodies)。
        // 已在位的不续(上面先返回)，免得反复调用把租约一直续下去
        CourtBodies.Lease(actor);
        PersonView person = PersonView.Of(actor);
        Kingdom home = RealmOf(person);
        if (home != null && home != kingdom)
        {
            SeatInUnion(kingdom, office, person);
            // 在位的成员国君被立为皇帝(权臣篡位、神力换君)：主位改记到帝国中央，原封国降为兼领。主位留在封国的话
            // IsEmperorPerson、头衔那边按主位判，不认他是皇帝(原版 setKing 时调用方已把人搬到中央，IsEmperor 为真)
            if (IsCore(kingdom)) MakePrimary(kingdom);
            return true;
        }
        office.Install(actor);
        return office.actor_id == actor.getID();
    }

    // 按人设君主：有实体的同上；没有实体的只在 DataMode 的国里能设(国官职按人任上，过 OfficeObject.Accepts(PersonView) 的门槛——
    // 在世、有族谱身份、没在押；幼主可以)。非 DataMode 的国要实体：先 KingdomRulerSummon / PersonRef.Take 落成再设
    public static bool Appoint(Kingdom kingdom, PersonView person)
    {
        if (person.Body != null) return Appoint(kingdom, person.Body);
        if (!person.Virtual || !DataMode(kingdom)) return false;
        OfficeObject office = Seat(kingdom);
        if (office == null) return false;
        long id = person.Id;
        if (id > 0 && office.actor_id == id && HolderOf(office).Id == id) return true;
        // 没有实体的人即位：先落成，带着实体把即位的事办齐——帝国即位登记(定年号、篡位改朝、即位分封)、余寿另定、从本国之俗、
        // 余寿另定、从本国之俗等还只收实体(见 EnthronedBody)。坐上了的不当场并回(即位的后续里还有人拿着这个实体)，
        // 办事租约过后月度并入再并(见 CourtBodies)；没坐上的当场并回。落成不了(复核不过、没处落)才按纯数据的人即位(EnthronedData)
        if (person.Identity != null)
        {
            Actor body = PersonRef.Take(person.Identity, null, out bool fresh);
            if (body != null)
            {
                bool seated = Appoint(kingdom, body);
                if (!seated) PersonRef.Release(body, fresh);
                return seated;
            }
        }
        Kingdom home = RealmOf(person);
        if (home != null && home != kingdom)
        {
            if (id <= 0) return false;
            SeatInUnion(kingdom, office, person);
            if (IsCore(kingdom)) MakePrimary(kingdom);
            return true;
        }
        office.SetPerson(person);
        return HolderOf(office).Identity != null && HolderOf(office).Identity == person.Identity;
    }

    // 君主把主位挪到另一国(帝国中央丢光了城、朝廷迁到别的成员国，见 Empire.checkActive)：人没离开君位，只是换了地方。
    // 非 DataMode 的国就是原来的 setKing(新国)。DataMode 下直接 Appoint 会被当成共主兼领(只挂名，主位还记在旧国那条官职上)——
    // 旧国随后灭亡、官职一删，他哪国的君主都不是了；所以先把旧主位卸下(不走离位入口：不排储君、帝国不收页)，再到新国正式就任
    // (新国原来的君主照 Install 卸任；即位入口照走，同一位皇帝帝国层不重复登记，见 Empire.CompleteSuccession)
    public static bool Relocate(Kingdom to, PersonView ruler)
    {
        if (to?.data == null || !ruler.Alive) return false;
        Kingdom home = RealmOf(ruler);
        if (home == to) return true;
        if (home != null && DataMode(home) && home.king == null && _leaving.Add(home))
        {
            try
            {
                OfficeObject old = home.GetOffice();
                if (old != null && old.actor_id == ruler.Id) ReleaseHolder(old, deceased: false);
                NoteDeparture(home);
            }
            finally
            {
                _leaving.Remove(home);
            }
            // 卸任换了一份视图(官身变了)：按族谱身份重新取
            if (ruler.Body == null && ruler.Identity != null) ruler = PersonView.Of(ruler.Identity);
            if (Appoint(to, ruler))
            {
                // 他还兼领着别国的：卸旧主位时主位先升到了兼领的一国(见 PromoteUnion)，到新国只算挂名——朝廷搬到哪，主位就记到哪
                MakePrimary(to);
                return true;
            }
            // 旧主位已卸、新国又没坐上(落成不了，按人任又过不了任官门槛)：在位的人不因朝廷搬家丢位子，原样记到新国的君位上
            if (ruler.Identity != null) ruler = PersonView.Of(ruler.Identity);
            Reseat(to, ruler);
            return IsRulerOf(ruler, to);
        }
        return Appoint(to, ruler);
    }

    // 入继：这个人要去坐 throne 这国的君位(官职就任，不是兼领)，他原来在别国的君位先出缺——走离位入口(记先君、照他排储君、
    // 记空位，是帝国中央的收页)。不然就任时换官身只是把那边的官职悄悄清掉，那边不知道先君是谁、储君还是上上任排的。
    // 原版 king 的国照旧(原版 setKing 不动他在别国的君位，各处自己先 removeKing)。兼领走 Appoint，不经这里
    internal static void VacateFormer(PersonView person, Kingdom throne)
    {
        if (_quiet || !Active || !person.Exists) return;
        Kingdom home = RealmOf(person);
        if (home == null || home == throne || !DataMode(home) || home.king != null) return;
        // 共主：兼领的各国一并出缺(主位在前)。只让出主位的话主位会升到兼领的一国(见 PromoteUnion)，他到新国就成了兼领而不是入继
        foreach (Kingdom realm in RealmsOf(person))
            if (realm != throne && DataMode(realm) && realm.king == null) Vacate(realm);
    }

    // 共主兼领：这国的君位上只挂他的编号(他的"在任"记的是主位那条官职)，人不搬家、不重给官身
    private static void SeatInUnion(Kingdom kingdom, OfficeObject office, PersonView person)
    {
        Predecessor before = Predecessor.Of(kingdom);
        ReleaseHolder(office, deceased: false);
        office.actor_id = person.Id;
        office.timestamp = World.world.getCurWorldTime();
        Seated(kingdom, person, before, move: false);
    }

    // 君位出缺(各处原来的 kingdom.removeKing() 改用它)：非 DataMode 的国就是原版 removeKing；DataMode 下走离位入口、国官职出缺、记空位。
    // 君主身故不用调它(身故入口自己会走，见 Dying/Died)
    public static void Vacate(Kingdom kingdom)
    {
        if (kingdom?.data == null) return;
        if (!DataMode(kingdom))
        {
            if (kingdom.king != null) kingdom.removeKing();
            return;
        }
        OfficeObject office = kingdom.GetOffice();
        if (office == null || office.actor_id <= 0) return;
        long id = office.actor_id;
        PersonView ruler = HolderOf(office);
        // 记着的人按人认不出(已故、查无此人、调任没清)：先君照编号找回族谱身份，找不到就只清位子
        PersonalClanIdentity identity = ruler.Exists ? ruler.Identity ?? ruler.Body?.GetPersonalIdentity() : PersonRef.Person(id, -1L);
        Depart(kingdom, ruler.Body, identity, id, deceased: !ruler.Exists);
    }

    // 离位的全套(DataMode)：离位入口 → 国官职出缺 → 记空位。同一国交接途中再进来的跳过
    private static void Depart(Kingdom kingdom, Actor body, PersonalClanIdentity identity, long id, bool deceased)
    {
        if (!_leaving.Add(kingdom)) return;
        try
        {
            Left(kingdom, body, identity, id);
            OfficeObject office = kingdom.GetOffice();
            if (office != null && office.actor_id == id) ReleaseHolder(office, deceased);
            NoteDeparture(kingdom);
        }
        finally
        {
            _leaving.Remove(kingdom);
        }
    }

    // 国灭(Kingdom.Dispose 之前，见 KingdomPatch.removeData)：君位上的人卸下来——只动官职，不办离位的事(国都没了，不排储君、不记空位)。
    // 不卸的话纯数据君主的"在任"一直指着一条没了的官职：按人看他还"在朝"，别的官任不上。原版 king 的国原版自己移走君主，不用管
    internal static void OnRealmRemoved(Kingdom kingdom)
    {
        if (!Active || kingdom?.data == null || kingdom.king != null) return;
        OfficeObject office = kingdom.GetOffice();
        if (office == null || office.actor_id <= 0 || !ReferenceEquals(office.meta_object, kingdom)) return;
        ReleaseHolder(office, deceased: false);
    }

    // 君位上的人卸下来(只动官职，不办离位的事)：主位的照官职卸任(记历任、生平)；兼领的只清编号
    // 共主的主位要卸了、人还在(主位国灭亡、只让出主位那一国、主位被别人顶掉；身故不算)而他还兼领着别国：先把主位升到其中一国
    // (见 PromoteUnion)，这条原主位就成了兼领，下面只清编号。OfficeObject.Install/SetPerson 卸君位的原任也走这里
    internal static void ReleaseHolder(OfficeObject office, bool deceased)
    {
        if (office == null || office.actor_id <= 0) return;
        long id = office.actor_id;
        _releasing++;
        try
        {
            if (!deceased && Active)
            {
                ActorExtension.ActorExtraData primary = PersonExtras.Get(id);
                if (primary != null && primary.is_on_office && primary.OfficeId == office.OfficeID) PromoteUnion(office, id);
            }
            Actor body = World.world?.units?.get(id);
            if (body?.data != null && !body.isRekt())
            {
                if (body.IsOnOffice() && body.GetOffice() == office)
                {
                    if (deceased) office.RemoveDeceased();
                    else
                    {
                        OfficeIdentity identity = body.HasOfficeIdentity() ? body.GetIdentity() : null;
                        body.EndOffice();
                        if (identity != null && identity.GetOfficeId() == office.OfficeID) identity.RemoveOffice();
                        else office.RemoveActor();
                    }
                }
            }
            else
            {
                ActorExtension.ActorExtraData extra = PersonExtras.Get(id);
                if (extra != null && extra.is_on_office && extra.OfficeId == office.OfficeID)
                {
                    if (deceased) office.RemoveDeceased();
                    else office.ReleaseVirtualHolder();
                }
            }
            if (office.actor_id == id) office.actor_id = -1L;
        }
        finally
        {
            _releasing--;
        }
    }

    // 正在由这里卸君位(下面的护栏据此放行)
    private static int _releasing;

    // OfficeObject.Release 的君位护栏：君主改纯数据的国里，在位的人被别处当普通官职"卸任"(罢官、改投别国前卸官、按官身摘官职……)时
    // 改走离位入口(Vacate：记先君、排储君、帝国收页、记空位)，返回真——调用方不用再卸。以前(原版 king)这些卸任只动官职这个影子，
    // 下一轮照 king 重写；现在官职就是君位，悄悄一卸就是没有离位后续的废立。不该动君位的几处(在任复核、罢官下狱流放、派系罢官、构陷)
    // 各自先拿 OnDataThrone 挡掉，到不了这里。记着的人已不在位的(已故、查无此人、调任没清)照常清；同一国交接途中再进来的由 Depart 吞掉
    internal static bool InterceptRelease(OfficeObject office)
    {
        if (_releasing > 0 || !Active || office == null || office.actor_id <= 0) return false;
        Kingdom realm = office.ThroneRealm;
        if (realm?.data == null || realm.isRekt() || !DataMode(realm) || realm.king != null) return false;
        if (!HolderOf(office).Exists) return false;
        Vacate(realm);
        return true;
    }

    // 这个人眼下坐在纯数据的君位上(主位)：罢官、构陷、在任复核这类"卸官"不动他——君位不是任官，废立要显式 Vacate。
    // 原版 king(非 DataMode 的国、古战、读档还没转换的)为假，那边照旧
    public static bool OnDataThrone(PersonView person)
    {
        if (!Active) return false;
        Kingdom realm = RealmOf(person);
        return realm != null && realm.king == null;
    }

    private static bool IsCore(Kingdom kingdom) => kingdom.IsEmpire() && kingdom.GetEmpire()?.CoreKingdom == kingdom;

    // 共主的主位要没了：从他兼领的国里挑一国升为主位(帝国中央优先，其次城多的)，"在任"与官身改记到那国的君位上。
    // 一个人只有一条"在任"(记主位)，兼领的君位上只挂编号、靠主位认(见 HolderOf)；不升的话主位一卸，兼领各国的君位跟着悄悄丢掉——
    // 不走离位入口、不记先君，本人还活着却成了平民(原版 king 是各国各存一个指针，丢一国不影响别国)。没有兼领的返回假
    private static bool PromoteUnion(OfficeObject leaving, long id)
    {
        if (World.world?.kingdoms == null) return false;
        Kingdom best = null;
        int bestRank = int.MinValue;
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt() || !DataMode(kingdom) || kingdom.king != null) continue;
            OfficeObject seat = kingdom.GetOffice();
            if (seat == null || seat == leaving || seat.actor_id != id || !ReferenceEquals(seat.meta_object, kingdom)) continue;
            int rank = (IsCore(kingdom) ? 1000000 : 0) + kingdom.countCities();
            if (rank <= bestRank) continue;
            best = kingdom;
            bestRank = rank;
        }
        if (best == null) return false;
        // 原主位照卸任记进历任(下面只清编号，不走官职的卸任：他没有离开君主的身份，不记"离任"生平、不换成卸任官员)
        Actor body = World.world.units?.get(id);
        string name = body?.data != null && !body.isRekt() ? body.getName() : PersonView.Of(id, -1L).Name;
        if (!string.IsNullOrEmpty(name)) leaving.history_officers?.Add(name);
        MovePrimary(best.GetOffice(), id);
        return true;
    }

    // 他已是这国的君主(兼领)而主位在别国：主位改记到这国(原主位成了兼领)。不是这国君主、主位已在这国的不动
    private static void MakePrimary(Kingdom to)
    {
        OfficeObject office = to?.GetOffice();
        if (office == null || office.actor_id <= 0 || !DataMode(to)) return;
        PersonView holder = HolderOf(office);
        if (!holder.Exists) return;
        Kingdom home = RealmOf(holder);
        if (home == null || home == to) return;
        MovePrimary(office, office.actor_id);
    }

    // 主位改记到 to 这条君位：扩展数据的"在任"、官身里的官职号(同 Reseat 末尾直接记上的写法)。不算换君，不走即位、离位入口
    private static void MovePrimary(OfficeObject to, long id)
    {
        if (to == null || id <= 0) return;
        Actor body = World.world?.units?.get(id);
        bool live = body?.data != null && !body.isRekt() && body.isAlive();
        ActorExtension.ActorExtraData data = live ? body.GetOrCreate() : PersonExtras.GetOrCreate(id);
        if (data == null) return;
        data.OfficeId = to.OfficeID;
        data.is_on_office = true;
        OfficeIdentity identity = data.officeIdentity;
        if (identity != null && identity.HasOffice())
        {
            if (live) identity.SetOfficeId(to.OfficeID, body);
            else identity.SetOfficeId(to.OfficeID, PersonView.Of(id, -1L));
        }
        to.actor_id = id;
        FactionPeople.InvalidateHolders();
    }

    #endregion

    #region 即位

    // 换君之前在位的人(原版 setKing 前缀里的旧 king、国官职上的原任)：即位入口靠它分"真换了人"还是"同一个人重设"
    public readonly struct Predecessor
    {
        public readonly long Id;
        public readonly PersonalClanIdentity Identity;

        public Predecessor(long id, PersonalClanIdentity identity)
        {
            Id = id;
            Identity = identity;
        }

        // 可能已死(setKing 盖掉一位死了还没移走的先君)：只取编号与族谱身份
        public static Predecessor Of(Actor actor) =>
            actor?.data == null ? default : new Predecessor(actor.data.id, actor.GetPersonalIdentity());

        public static Predecessor Of(PersonView person) =>
            !person.Exists ? default : new Predecessor(person.Id, person.Identity ?? person.Body?.GetPersonalIdentity());

        public static Predecessor Of(Kingdom kingdom) => Of(kingdom.RulerPerson());
    }

    // 读档转换时把在位的君主挂上国官职：只就位，不算即位(不走即位入口)
    private static bool _quiet;

    // DataMode 下国官职任上了人(OfficeObject.Install / SetPerson / 兼领)：住到都城，走即位入口
    internal static void Seated(Kingdom kingdom, PersonView person, Predecessor before, bool move = true)
    {
        if (kingdom?.data == null || !person.Exists) return;
        City capital = kingdom.capital;
        Actor body = person.Body;
        if (move && capital?.data != null && !capital.isRekt())
        {
            if (body != null)
            {
                if (body.city != capital) body.joinCity(capital);
                if (capital._city_tile != null) body.goTo(capital._city_tile);
            }
            else person.MoveTo(capital);
        }
        if (_quiet) return;
        Enthroned(kingdom, body, person, before, false);
    }

    // 即位入口(按人)：新君已在位(原版 king 已设好，或国官职已任上)之后的全套后续——余寿、宗族与姓、从本国之俗、帝位更替日志、
    // 本国宗族、接头衔、定爵位、推恩与共主、帝国即位登记(Empire.CompleteSuccession)、宗主换君、即位大赦、撤储位。
    // 原版 setKing 的后缀(KingdomPatch.new_emperor)与 DataMode 下的就任(Seated)都调它
    public static void Enthroned(Kingdom kingdom, PersonView ruler, Predecessor before, bool fromLoad = false) =>
        Enthroned(kingdom, ruler.Body, ruler, before, fromLoad);

    // 给原版 setKing 后缀用：实体直接传进来(原版不管他死没死，设了就是；死了的人物视图取不到)
    public static void Enthroned(Kingdom kingdom, Actor body, Predecessor before, bool fromLoad) =>
        Enthroned(kingdom, body, PersonView.Of(body), before, fromLoad);

    private static void Enthroned(Kingdom kingdom, Actor body, PersonView person, Predecessor before, bool fromLoad)
    {
        if (kingdom?.data == null || body == null && !person.Exists) return;
        if (AncientWarfareCompatibility.OwnsObject(kingdom)) return;
        long id = body?.data != null ? body.data.id : person.Id;
        // 真换了人(不是读档接回、不是同一个人重设)
        bool changed = !fromLoad && (before.Id <= 0 || before.Id != id);
        SpecificClan previousHouse = changed && !ModClass.IS_CLEAR
            ? kingdom.GetSpecificClan() ?? before.Identity?._specificClan : null;
        if (body != null) EnthronedBody(kingdom, body, before, fromLoad, changed);
        else EnthronedData(kingdom, person, changed, fromLoad);
        // 君位记上他：非 DataMode 的国时国官职跟着 king 记(各处直接 setKing 不经官职，以前要等下一轮国类检查)；DataMode 下官职本来就是准的
        if (!DataMode(kingdom))
        {
            OfficeObject office = kingdom.GetOffice();
            if (office != null && id > 0 && kingdom.king == body && office.actor_id != id) office.actor_id = id;
        }
        else if (changed) NoteAccession(kingdom, body, id, body != null ? body.getName() : person.Name);
        if (changed && !ModClass.IS_CLEAR && (body?.isAlive() ?? person.Alive)) ObserveFlag(kingdom, previousHouse);
    }

    private static void ObserveFlag(Kingdom kingdom, SpecificClan previousHouse)
    {
        try
        {
            KingdomFlagSystem.ObserveAccession(kingdom, previousHouse);
        }
        catch (Exception)
        {
            // 记不上沿革不影响即位
        }
    }

    // 有实体的新君(原版 king，或 DataMode 下带着实体就任的)：原来 KingdomPatch.new_emperor 的全部内容
    private static void EnthronedBody(Kingdom kingdom, Actor pActor, Predecessor before, bool pFromLoad, bool changed)
    {
        // 真实年龄：新君即位时已到或将到天年的，按即位时的年纪另定余寿(见 RealisticAgeSystem.OnCrowned)
        if (changed && !ModClass.IS_CLEAR) RealisticAgeSystem.OnCrowned(pActor);
        if (ModClass.IS_CLEAR) return;
        // 即位时姓本族的姓(华夏宗族)，世系、年号诏书上不会写成随错的姓
        pActor.CheckSpecificClan(false);
        SurnameInheritanceSystem.EnforceClanSurname(pActor.GetPersonalIdentity());
        // 周制、只有贵族称姓的时代：平民起名时无氏，即位后按君主身份补上(读档时也补，修旧档里已在位的)
        PrehistoricClanSystem.RefreshShownSurname(pActor);
        // 外族出身的新君改从本国之俗(国家文化同化君主，不是君主改国家，见 CultureService.AssimilateRuler)
        if (!pFromLoad) CultureService.AssimilateRuler(kingdom, pActor);
        if (!pFromLoad && kingdom.IsEmpire()) LogEmperorChange(kingdom, pActor, before);
        pActor.CheckSpecificClan();
        // 新君的原版氏族跟着宗族走(人物档案上"氏族""宗族"一致)
        SpecificClanManager.SyncVanillaClan(pActor);
        kingdom.SetSpecificClan(pActor.GetSpecificClan());
        kingdom.TransferRealmTitlesToRuler(pActor);
        (kingdom.GetEmpire() ?? kingdom.GetTakenAllianceEmpire())?.SynchronizeLandedLegalTitles(kingdom);
        foreach (var kt in ModClass.KINGDOM_TITLE_MANAGER)
        {
            if (kt.main_kingdom == kingdom)
            {
                if (kt.owner != pActor) pActor.AddOwnedTitle(kt);
            }
        }

        Regime regime = kingdom.GetRegime();
        if (regime?.type == RegimeType.Feudalism)
        {
            KingdomType kingdomType = EmpireCraftKingdomBehCheckKingdomType.CalcKingdomType(kingdom);
            if (WesternPeerageRules.TryGetRulerLevel(kingdomType, out PeeragesLevel level))
            {
                pActor.SetPeeragesLevel(level);
            }
        }
        // 流官只领官职，不随所辖法理得爵
        else if (kingdom.HasMainTitle() && !kingdom.IsOfficialSeat())
        {
            if (kingdom.IsInEmpire() && !kingdom.IsEmpire())
            {
                Empire localEmpire = kingdom.GetEmpire();
                bool isImperialClan = pActor.GetSpecificClan() != null &&
                                      SpecificClanManager.SameLineage(pActor.GetSpecificClan(), localEmpire?.EmpireSpecificClan);
                pActor.SetPeeragesLevel(isImperialClan
                    ? PeeragesLevel.peerages_2
                    : PeeragesLevel.peerages_3);
                localEmpire?.SynchronizeLandedLegalTitles(kingdom);
            }
            else if (!kingdom.IsInEmpire())
            {
                pActor.SetPeeragesLevel(PeeragesLevel.peerages_1);
            }
        }
        // 推恩令下一人不得兼领两国：他原来统治的封国从宗室另立，或收归郡县
        if (!pFromLoad) GraceEdictService.OnKingCrowned(kingdom, pActor);
        // 共主联盟：同一君主名下不在帝国里的王国自动结盟，以盟主国的名字命名
        if (!pFromLoad) PersonalUnionService.OnKingCrowned(kingdom, pActor);
        if (kingdom.IsEmpire())
        {
            Empire empire = kingdom.GetEmpire();
            // 即位后续(登记、重立储君、汗位/哈里发更替之乱、水土、即位分封)：与中央改成继承人的国、月度补登记共用，
            // 同一次换君只走一遍(见 Empire.CompleteSuccession)
            if (changed) empire?.CompleteSuccession(pActor);
            else empire?.RepairFoundingEmperorMarker();
            LogService.LogInfo("触发原版选择国王");
            kingdom.RemoveHeir();
            return;
        }
        // 不是帝国的宗主换了君主：改从游牧的附庸可能起兵独立(见 ShuiTuSystem)；独立的游牧国按草原旧俗诸子分帐(见 NomadAppanageSystem)
        if (changed)
        {
            ShuiTuSystem.OnOverlordSucceeded(kingdom);
            NomadAppanageSystem.OnChieftainSucceeded(kingdom, pActor);
            // 不在帝国里的王国新君即位大赦(帝国之内的封国换君不赦，见 EmpireLawSystem.OnRulerAccession)
            EmpireLaw.EmpireLawSystem.OnRulerAccession(kingdom, pActor);
        }
        kingdom.RemoveHeir();
    }

    // 没有实体的新君(DataMode 下国官职按人任上的)。按人设君主(Appoint(国, 人))先落成、带着实体走 EnthronedBody，一样不少；
    // 走到这里的是落成不了的(复核不过、没处落)和改制挪官职这类直接 SetPerson 的，按人办得了的都办——姓、本国宗族、做过君主的记号、
    // 推恩、共主结盟、宗主换君、诸子分帐、非帝国王国的大赦、撤储位。帝国中央的即位登记(定年号、篡位改朝、即位分封，Empire.CompleteSuccession)这里不办：
    // 帝国每月见"皇帝在位却没登记"会请他出面补做一整套(Empire.RepairUnregisteredEmperor，落成 → 登记 → 并回)。
    // 余寿另定(没有实体的人天年记在族谱身份上，照旧走)、从本国之俗仍在实体路径处理。
    private static void EnthronedData(Kingdom kingdom, PersonView person, bool changed, bool fromLoad)
    {
        if (ModClass.IS_CLEAR) return;
        PersonalClanIdentity identity = person.Identity;
        SurnameInheritanceSystem.EnforceClanSurname(identity);
        if (identity?._specificClan != null) kingdom.SetSpecificClan(identity._specificClan);
        // 做过君主(死后留在人物表里；有实体的由 People 同步时按 isKing 记)
        if (person.Record != null) person.Record.ruled = true;
        // 本国名下的头衔按人记到新君名下(主头衔排最前；同 EnthronedBody 的 TransferRealmTitlesToRuler，见 TitleHolders.Enthrone)
        TitleHolders.Enthrone(kingdom, person);
        // 推恩令下一人不得兼领两国(按人；同 EnthronedBody)
        if (!fromLoad)
        {
            GraceEdictService.OnKingCrowned(kingdom, person);
            PersonalUnionService.OnKingCrowned(kingdom, person);
        }
        if (changed && !kingdom.IsEmpire())
        {
            ShuiTuSystem.OnOverlordSucceeded(kingdom);
            // 独立的游牧国按草原旧俗诸子分帐(人物版；带实体即位的走 EnthronedBody 那一行，两条路只走一条)
            NomadAppanageSystem.OnChieftainSucceeded(kingdom, person);
            EmpireLaw.EmpireLawSystem.OnRulerAccession(kingdom, person);
        }
        kingdom.RemoveHeir();
    }

    // 诊断：帝位每次更替记一行——先帝与新帝的姓名、宗族、年龄，是谁(哪段代码)把新帝扶上去的，
    // 用来查"皇帝一直换姓、年纪都很小"
    private static void LogEmperorChange(Kingdom kingdom, Actor emperor, Predecessor previous)
    {
        try
        {
            PersonalClanIdentity before = previous.Identity ??
                                          SpecificClanManager.getPerson(kingdom.GetOrCreate().last_ruler_identity_id);
            string Describe(string name, string clan, int age) => $"{name}(宗族={clan ?? "无"},{age}岁)";
            string oldText = before == null ? "无"
                : Describe(before.name ?? before._actor?.getName(), before._specificClan?.name, before.age);
            emperor.CheckSpecificClan(false);
            string newText = Describe(emperor.getName(), emperor.GetSpecificClan()?.name, emperor.getAge());
            bool sameClan = before?._specificClan != null && before._specificClan == emperor.GetSpecificClan();
            bool branch = !sameClan && SpecificClanManager.SameLineage(before?._specificClan, emperor.GetSpecificClan());
            var frames = new global::System.Diagnostics.StackTrace(1, false).GetFrames() ?? Array.Empty<global::System.Diagnostics.StackFrame>();
            // 来源里不列即位入口自己这几层(原版 setKing 的后缀、就任、设君主)
            string source = string.Join(" ← ", frames.Select(frame => frame.GetMethod())
                .Where(method => method?.DeclaringType?.Namespace?.StartsWith("EmpireCraft") == true &&
                                 method.DeclaringType != typeof(KingdomRulers) && method.Name != "new_emperor")
                .Select(method => method.DeclaringType.Name + "." + method.Name).Distinct().Take(5));
            LogService.LogInfo($"[EmpireCraft][帝位更替] {kingdom.GetKingdomName()}：{oldText} → {newText} " +
                               $"{(sameClan ? "同宗" : branch ? "同宗支系" : "换宗族")} 来源={source}");
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][帝位更替] 记录失败: {exception.Message}");
        }
    }

    #endregion

    #region 离位

    // 正在办离位(先君交接)的国。原版 removeKing 的前缀跑完原版才把 king 置空，这期间任何地方调 hasKing()
    // 都会因为先君已死再进 removeKing，又进一遍继承，互相调用停不下来；DataMode 下的 Depart 同样防重入
    private static readonly HashSet<Kingdom> _leaving = new();

    // 身故入口里已按先君排过储君的(国，先君编号)：随后的离位不再排第二遍(DataMode；原版 king 的那条路记在 PersonDeath.SuccessionPrepared)
    // 记的是排的那一刻(世界时间)：身故前半(Dying)与随后的离位在同一帧里，只认刚记下的。Dying 之后身后事抛了错、死被别的补丁挡下，
    // 记号没人取；日后这人被废时不能凭一个陈年记号就当"已排过储君"
    private static readonly Dictionary<(long kingdom, long ruler), double> _prepared = new();

    private static bool TakePrepared(long kingdom, long ruler)
    {
        if (!_prepared.TryGetValue((kingdom, ruler), out double at)) return false;
        _prepared.Remove((kingdom, ruler));
        return World.world != null && Math.Abs(World.world.getCurWorldTime() - at) < 1d;
    }

    // 刚身故的君主实体(编号)与他主位的国：Died 记、战时兼并那一行取(见 TakeDemisedRealm)
    private static long _demisedId = -1L;
    private static Kingdom _demisedRealm;

    // 战时兼并(ActorPatch.DieOnce 末尾，CityExtension.TryResolveKingDeathAnnexation)认"刚身故的这位是哪国的君主"：只认这一回
    // 身故入口里确实走了君主身故的(Died 刚记下的)。以前按"该国眼下空位且上一位君主是他"认——被废后在世的旧君日后死去、
    // 该国又恰好还空着(无人可继时空位会很久)，会被当成君主身故触发兼并
    internal static Kingdom TakeDemisedRealm(Actor deceased)
    {
        long id = _demisedId;
        Kingdom realm = _demisedRealm;
        _demisedId = -1L;
        _demisedRealm = null;
        if (id <= 0 || deceased?.data == null || deceased.data.id != id) return null;
        return realm?.data != null && !realm.isRekt() && DataMode(realm) && !realm.HasRulerPerson() ? realm : null;
    }

    public static void ResetWorldState()
    {
        _leaving.Clear();
        _prepared.Clear();
        _demisedId = -1L;
        _demisedRealm = null;
        _convertPending = false;
        _revertPending = false;
        _convertRoot = null;
    }

    // 原版 removeKing 的前缀(KingdomPatch.emperor_left)调：办离位入口。返回假表示同一国交接途中又进来了，
    // 这一回连原版本体一起跳过(hasKing() 照样返回 false，外层走完再移除先君)
    public static bool LeavingVanilla(Kingdom kingdom)
    {
        if (!_leaving.Add(kingdom)) return false;
        try
        {
            Actor king = kingdom.king;
            Left(kingdom, king, king?.GetPersonalIdentity(), king?.data?.id ?? -1L);
        }
        finally
        {
            _leaving.Remove(kingdom);
        }
        return true;
    }

    // 离位入口(按人)：废立、兵变、篡位、禅让、身故，君主离开君位那一刻(人还在位上)办的事——记先君、排储君人选(不落成)、
    // 头衔记回国里、撤本国罪魁、卸君位官身、帝国收页(Empire.EmperorLeft)。只办事，不动君位：
    // 要把君位空出来用 Vacate(国)(它会调到这里)。原版 removeKing 走 LeavingVanilla
    public static void Leaving(Kingdom kingdom, PersonView ruler)
    {
        if (kingdom?.data == null || !_leaving.Add(kingdom)) return;
        try
        {
            Left(kingdom, ruler.Body, ruler.Identity ?? ruler.Body?.GetPersonalIdentity(), ruler.Id);
        }
        finally
        {
            _leaving.Remove(kingdom);
        }
    }

    // king：先君的实体(原版那条路可能已死；纯数据君主为空)；identity：先君的族谱身份
    private static void Left(Kingdom kingdom, Actor king, PersonalClanIdentity identity, long id)
    {
        // 原版 king 还是他的(非 DataMode 的国；或 DataMode 的国读档还没转换)照原版那条路办
        bool data = DataMode(kingdom) && !(king != null && kingdom.king == king);
        if (king != null || identity != null)
        {
            kingdom.GetOrCreate().last_ruler_identity_id = identity?.id ?? -1L;
            // 废立、兵变、篡位、禅让、身故都走这里：只排储君人选、不落成(新君未必是他)，落成交给王位检查即位那一刻。
            // 身故的那一回身故入口已按先君排过(见 Dying)，不排第二遍
            bool prepared = TakePrepared(kingdom.id, id);
            if (!prepared && king != null && !data) prepared = PersonDeath.TakeSuccessionPrepared(king);
            if (!prepared) EmpireCraftKingdomBehCheckHeir.PrepareForSuccession(kingdom, identity, realize: false);
        }
        kingdom.SyncRealmTitlesFromRuler(king);
        if (kingdom.HasMainCrime()) kingdom.RemoveMainCrime();
        if (!data)
        {
            // 原版 king：摘先君的官身(连带国官职出缺)；不经官职直接 setKing 上来的没有官身，君位上记的编号这里清掉
            if (king != null && king.HasOfficeIdentity())
            {
                var officeIdentity = king.GetIdentity();
                officeIdentity?.RemoveOffice();
            }
            OfficeObject office = kingdom.GetOffice();
            if (office != null && id > 0 && office.actor_id == id) office.actor_id = -1L;
            if (kingdom.IsEmpire()) kingdom.GetEmpire()?.EmperorLeft();
            return;
        }
        // DataMode：国官职由调用方(Depart)卸；帝国收页——先帝有实体的照实体，没有实体的(寿终、病故、被废的纯数据皇帝)
        // 照族谱身份收(Empire.EmperorLeftData)，帝王纪不断页
        if (!kingdom.IsEmpire()) return;
        Empire empire = kingdom.GetEmpire();
        if (empire == null) return;
        if (king?.data != null) empire.EmperorLeft(king);
        else empire.EmperorLeftData(identity, id);
    }

    #endregion

    #region 身故

    // 君主身故的上下文：Dying 在人还在世、还在位时取，Died 在人物共用的身后事(PersonDeath.Settle)之后收尾
    public sealed class Demise
    {
        public PersonView Dead;
        public long Id;
        public PersonalClanIdentity Identity;
        // 主位的国
        public Kingdom Primary;
        // 他君临的全部国家(非 DataMode 的国时只有主位——兼领的由 PersonalUnionService.OnRulerDying 与原版 hasKing 处理，同以前)
        public List<Kingdom> Realms;
        // 主位国名下的头衔(交头衔时本国的留在国里，见 HandTitles)
        public HashSet<long> RealmTitleIds;
    }

    // 君主身故·前半(按人)：人还在世、还在位的那一刻调。不是君主返回空。
    // 记先君、排储君人选(不落成)、封国国君谥、共主分国、头衔记回国里。
    // 地图上的人由 ActorPatch.Die 调；没有实体的君主由 PersonDeath.Settle 调(族谱寿终病故遇刺、处死)
    public static Demise Dying(PersonView dead, AttackType type = AttackType.Other)
    {
        Kingdom primary = RealmOf(dead);
        if (primary == null) return null;
        Actor body = dead.Body;
        PersonalClanIdentity identity = dead.Identity ?? body?.GetPersonalIdentity();
        var demise = new Demise
        {
            Dead = dead,
            Id = dead.Id,
            Identity = identity,
            Primary = primary,
            Realms = Active ? RealmsOf(dead) : new List<Kingdom> { primary }
        };
        primary.GetOrCreate().last_ruler_identity_id = identity?.id ?? -1L;
        // 只排储君人选、不落成：落成交给王位检查即位那一刻(见 EmpireCraftKingdomBehCheckHeir.PrepareForSuccession)。
        // 随后的离位(原版 removeKing → LeavingVanilla，或 DataMode 的 Died)不再排第二遍
        EmpireCraftKingdomBehCheckHeir.PrepareForSuccession(primary, identity, realize: false);
        if (DataMode(primary)) _prepared[(primary.id, demise.Id)] = World.world.getCurWorldTime();
        else if (body != null) PersonDeath.NoteSuccessionPrepared(body);
        if (!primary.IsEmpire() && primary.IsInEmpire())
        {
            primary.GetOrCreate().last_king_identity_id = identity?.id ?? -1L;
            // 封国国君身后定谥(湘文侯)；没有实体的国君照人物视图定
            FeudalPosthumousSystem.OnRulerDied(dead, primary, type);
        }
        // 共主去世：城邦跟随盟主新君，封建王国按长幼分给子女(按人，没有实体的共主也分)
        PersonalUnionService.OnRulerDying(dead);
        primary.SyncRealmTitlesFromRuler(body);
        demise.RealmTitleIds = primary.GetRealmTitleIds().ToHashSet();
        return demise;
    }

    // 身故的人名下的头衔(ActorPatch.Die 在人物共用的身后事之后调；不是君主的 demise 传空)：
    // 君主身故、头衔交给储君。储君没有实体(立储不落成)的：先君名下只有本国的头衔，留在国里等新君即位时接，不落成；
    // 还有本国以外的头衔(不交就散了)才这时落成接过去，落成不了的照没有储君。
    // 这一支管有实体的死者(纯数据君主落成的实体名下的头衔取名单时已对齐，见 TitleHolders.SyncBody)；没有实体的死者走下面按人的那一支
    public static void HandTitles(Actor dead, Demise demise)
    {
        if (dead?.data == null) return;
        Kingdom realm = demise?.Primary;
        HashSet<long> realmTitleIds = demise?.RealmTitleIds ?? new HashSet<long>();
        Actor heirBody = realm?.GetHeir();
        if (heirBody == null && realm != null && realm.HasHeir() &&
            dead.GetOwnedTitle()?.Any(titleId => !realmTitleIds.Contains(titleId)) == true)
            heirBody = EmpireCraftKingdomBehCheckHeir.HeirBody(realm);
        var titles = dead.GetOwnedTitle()?.ToList();
        if (titles == null || titles.Count == 0) return;
        if (heirBody != null)
        {
            foreach (var titleID in titles)
            {
                var title = ModClass.KINGDOM_TITLE_MANAGER.get(titleID);
                heirBody.AddOwnedTitle(title);
            }
            return;
        }
        foreach (var titleID in titles)
        {
            var title = ModClass.KINGDOM_TITLE_MANAGER.get(titleID);
            if (realmTitleIds.Contains(titleID))
            {
                dead.GetOwnedTitle()?.Remove(titleID);
                if (title?.owner == dead) title.owner = null;
            }
            else
            {
                title?.SetOwner(null);
            }
        }
    }

    // 没有实体的君主身故(PersonDeath.Settle)：头衔按人交接——本国名下的留在国里(新君即位自然接上)，本国以外的交储君
    // (储君有没有实体都行，不为这个落成)，没有储君的放掉(见 TitleHolders.Bequeath)。有实体的转上面那一支
    public static void HandTitles(PersonView dead, Demise demise)
    {
        if (dead.Body != null)
        {
            HandTitles(dead.Body, demise);
            return;
        }
        if (!Active || !dead.Exists || demise == null) return;
        Kingdom realm = demise.Primary;
        PersonView heir = realm?.data != null && !realm.isRekt() && realm.HasHeir() ? realm.GetHeirPerson() : default;
        TitleHolders.Bequeath(dead, heir, demise.RealmTitleIds ?? new HashSet<long>());
    }

    // 君主身故·后半：人物共用的身后事办完之后调。原版 king 的那条路这里不用做什么——原版 die 随后 removeKing，
    // 走 LeavingVanilla；DataMode 的国(原版 king 是空的，原版不会替他离位)在这里办离位、国官职出缺、记空位，
    // 王位检查等空位间隔走完照常即位
    public static void Died(Demise demise)
    {
        if (demise?.Realms == null) return;
        Actor body = demise.Dead.Body;
        foreach (Kingdom realm in demise.Realms)
        {
            if (realm?.data == null || realm.isRekt() || !DataMode(realm)) continue;
            // 读档还没转换、原版 king 还是他的：交原版
            if (realm.king != null && realm.king == body) continue;
            Depart(realm, body, demise.Identity, demise.Id, deceased: true);
        }
        // 战时兼并(都城七成沦陷时君主身故即失国)：有实体的由 ActorPatch.DieOnce 末尾那行办(这里记下他是哪国的君主，那边取，
        // 见 TakeDemisedRealm)，这里只办没有实体的君主，别重复
        if (body == null)
        {
            Kingdom primary = demise.Primary;
            if (primary?.data != null && !primary.isRekt() && DataMode(primary))
                primary.TryResolveRulerDeathAnnexation(demise.Dead.Name);
        }
        else if (demise.Primary?.data != null && DataMode(demise.Primary) && demise.Primary.king == null)
        {
            _demisedId = demise.Id;
            _demisedRealm = demise.Primary;
        }
    }

    // 并回人口(不是身故)时君主名下的头衔(PersonDeath.OnFolded)：原版 king 并不回去，头衔不动；
    // DataMode 的君主实体并回后还是君主，头衔照旧是他的(头衔按人认，见 TitleHolders)，只把要销毁的实体从头衔上放开——
    // 放开前本国的头衔先记到国名下(头衔跟君位走靠的是这张名单)。返回真表示已处理(调用方不用再放)
    public static bool ParkTitles(Actor actor)
    {
        if (actor?.data == null) return false;
        if (actor.isKing()) return true;
        if (!Active || !actor.IsRulerPerson()) return false;
        foreach (Kingdom realm in RealmsOf(actor)) realm.SyncRealmTitlesFromRuler(actor);
        return TitleHolders.Detach(actor);
    }

    #endregion

    #region 原版记的账(DataMode 下模组接手)

    // 原版 setKing/removeKing 记的几样(君主总数、历任君主、在位起始、空位间隔)，king 留空后没人记了：
    // 即位入口、离位入口在 DataMode 下照原样记。原版存档字段 kingID 保持 -1(原版存档时按 hasKing 自己写 -1)。
    // 王族(royal_clan_id)：带着实体即位的照实体的原版氏族记；纯数据的人没有原版氏族，不动(国旗沿革那边 7.5 后面的段接)
    private static void NoteAccession(Kingdom kingdom, Actor body, long id, string name)
    {
        KingdomData data = kingdom.data;
        double now = World.world.getCurWorldTime();
        data.total_kings++;
        CloseReign(data, now);
        data.past_rulers ??= new List<LeaderEntry>();
        data.past_rulers.Add(new LeaderEntry
        {
            id = id,
            name = name,
            color_id = data.color_id,
            timestamp_ago = now
        });
        if (data.past_rulers.Count > 30) data.past_rulers.RemoveAt(0);
        data.timestamp_king_rule = now;
        data.kingID = -1L;
        if (body?.clan != null) data.royal_clan_id = body.clan.id;
    }

    // 君位空出来：历任里这一位的在位到此为止；空位间隔同原版(5~20 秒后王位检查才选新君，见 EmpireCraftKingdomBehCheckKing)
    private static void NoteDeparture(Kingdom kingdom)
    {
        CloseReign(kingdom.data, World.world.getCurWorldTime());
        kingdom.data.timer_new_king = Randy.randomFloat(5f, 20f);
    }

    private static void CloseReign(KingdomData data, double now)
    {
        if (data.past_rulers == null || data.past_rulers.Count == 0) return;
        LeaderEntry last = data.past_rulers[data.past_rulers.Count - 1];
        if (!(last.timestamp_end >= last.timestamp_ago)) last.timestamp_end = now;
    }

    #endregion

    #region 旧档转换(读档时一次；DataMode 才转)

    private static bool _convertPending;
    private static string _convertRoot;

    // 读档末尾(DataManager.LoadAll，紧跟城主的 ScheduleConversion)记下：世界读完后头一帧把原版君主实体转成纯数据君主
    public static void ScheduleConversion(string loadRootPath)
    {
        _convertPending = Active;
        _revertPending = true;
        _convertRoot = loadRootPath;
    }

    // 每帧(ModClass.Update，排在城主转换之后：城主恰是本国君主的坏档先由那边清掉城主字段)：读完档才转，只转一次
    public static void TickConversion()
    {
        if (!_convertPending && !_revertPending) return;
        if (World.world?.kingdoms == null || !Config.game_loaded || SmoothLoader.isLoading()) return;
        ConvertNow();
    }

    public static void ConvertNow()
    {
        _convertPending = false;
        bool revert = _revertPending;
        _revertPending = false;
        if (World.world?.kingdoms == null) return;
        if (revert)
        {
            try
            {
                Revert();
            }
            catch (Exception exception)
            {
                LogService.LogError($"[EmpireCraft] 纯数据君主落成回原版君主失败: {exception}");
            }
        }
        if (!Active) return;
        try
        {
            Convert();
        }
        catch (Exception exception)
        {
            LogService.LogError($"[EmpireCraft] 君主转纯数据失败: {exception}");
        }
    }

    // 读档转换以外来的原版君主实体：新世界立国、剧本搭局是在载入途中设的君主(那时原版 setKing 照常跑，见 KingdomPatch.before_new_emperor)，
    // 又不经读档转换——每轮国类检查(Sync)见 DataMode 的国原版 king 还在，就照读档转换的办法当场转(整批：共主兼领的几国要一起分主位)。
    // 不是读来的存档，不用备份；读档后还在等转换的(那边要先备份)不抢
    private static void AdoptVanillaKing(Kingdom kingdom)
    {
        if (_convertPending || kingdom.king == null || !DataMode(kingdom)) return;
        Actor king = kingdom.king;
        // 死了还没移走的、船：交原版照常移走
        if (king.data == null || king.isRekt() || !king.isAlive() || king.IsWarMachine()) return;
        if (World.world?.kingdoms == null || !Config.game_loaded || SmoothLoader.isLoading()) return;
        try
        {
            Convert(backup: false);
        }
        catch (Exception exception)
        {
            LogService.LogError($"[EmpireCraft] 君主转纯数据失败: {exception}");
        }
    }

    // 原版君主实体转成纯数据君主(2026-12-02 用户定"读档时把君主实体并回成纯数据，照旧在位，转换前备份，收藏的、镜头跟着的留在地图上")：
    // 国官职挂上他(编号不变、照旧在位，不算即位)，清掉原版 Kingdom.king 与存档里的 kingID(不经 removeKing，那会走离位、排储君、帝国收页)，
    // 职业改回平民(留着君主职业会接着按原版君主的决策建城、改王国文化)，再并回人口；收藏的、镜头跟着的、名将名臣这类要角、
    // 谋划里的、剧本有戏的照旧留在地图上(在位不变)。共主兼领的几国：主位(他本人所在的国)正式任上，其余只挂名。
    // 有要转的才先把这份存档整个目录备份一份(与城主转换共用，同一份存档只备一次，见 SaveBackups)
    private static void Convert(bool backup = true)
    {
        var targets = new List<(Kingdom kingdom, Actor king)>();
        foreach (Kingdom kingdom in World.world.kingdoms.ToList())
        {
            if (!DataMode(kingdom) || kingdom.isRekt() || kingdom.king == null) continue;
            Actor king = kingdom.king;
            if (king.data == null || king.isRekt() || !king.isAlive() || king.IsWarMachine())
            {
                // 死了还没移走的、船：交原版照常移走(hasKing 见他已死会 removeKing，走离位入口)
                continue;
            }
            targets.Add((kingdom, king));
        }
        if (targets.Count == 0) return;
        if (backup) SaveBackups.Once(_convertRoot, "君主转换前");
        int folded = 0, kept = 0, vacant = 0, unions = 0;
        // 已正式任上(有了主位)的君主：他名下别的国才挂名
        var seated = new HashSet<Actor>();
        // 编号先记下：主位那一国办完他多半已并回(实体销毁)，轮到兼领的国时取不到了
        Dictionary<Actor, long> ids = targets.Select(pair => pair.king).Distinct().ToDictionary(king => king, king => king.getID());
        // 主位在前(本人所在的国)：先正式任上，兼领的再挂名
        foreach ((Kingdom kingdom, Actor king) in targets.OrderBy(pair => pair.king.kingdom == pair.kingdom ? 0 : 1).ToList())
        {
            try
            {
                OfficeObject office = Seat(kingdom);
                kingdom.clearKingData();
                kingdom.data.kingID = -1L;
                // 职业当场改回平民(不等下面任上)：国官职建不出来的那一国到此为止，留着君主职业 isKing() 还是真——
                // 按人认他成了所在国的君主、也并不回去
                if (king.data != null && !king.isRekt() && king.isAlive() && king.isKing()) king.setProfession(UnitProfession.Unit);
                if (office == null)
                {
                    vacant++;
                    continue;
                }
                long id = ids[king];
                // 兼领：只挂名。本人所在的国不是他君临的任何一国的(少见)：排在最前的那一国当主位，不然哪国都只挂名、没有主位，就不算君主了
                if (king.kingdom != kingdom && seated.Contains(king))
                {
                    if (office.actor_id != id) ReleaseHolder(office, deceased: false);
                    office.actor_id = id;
                    unions++;
                    continue;
                }
                king.setProfession(UnitProfession.Unit);
                if (office.actor_id != id || !king.IsOnOffice() || king.GetOffice() != office)
                {
                    // 不经官职直接 setKing 上来的君主没有"在任"：这时正式任上(只就位，不走即位入口)
                    if (office.actor_id == id) office.actor_id = -1L;
                    _quiet = true;
                    try
                    {
                        office.Install(king);
                    }
                    finally
                    {
                        _quiet = false;
                    }
                }
                if (office.actor_id != king.getID() || !king.IsOnOffice())
                {
                    vacant++;
                    continue;
                }
                seated.Add(king);
                if (StaysOnMap(king))
                {
                    kept++;
                    continue;
                }
                // 并回人口要有族谱身份才留得住人：先补身份，补不上的留在地图上
                if (king.GetPersonalIdentity() == null) king.CheckSpecificClan();
                if (king.GetPersonalIdentity() == null || king.city == null)
                {
                    kept++;
                    continue;
                }
                // 旧档的头衔只按实体记主人：并回前补记族谱身份，不然本国名单以外的头衔(丢了城还在名下的、皇帝留在自己名下的帝国法理)
                // 并回后成了无主(见 TitleHolders.NoteOwner)
                TitleHolders.NoteOwner(king);
                VirtualGenealogySystem.Unrealize(king);
                if (king.isAlive() && !king.isRekt()) kept++;
                else folded++;
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft] 君主转纯数据跳过 {kingdom.data?.name}: {exception.Message}");
            }
        }
        LogService.LogInfo($"[EmpireCraft] 君主转纯数据：{targets.Count} 国，并回人口 {folded} 人，留在地图上 {kept} 人，" +
                           $"共主兼领挂名 {unions} 国，任不上另补 {vacant} 国");
    }

    // 反向兜底(读档后一次，与上面的转换反着来)：不是 DataMode 的国(玩家关了纯净地图、国被古战接管)原版 king 空着、
    // 君位上却记着在世的人——纯数据君主的档换了模式读进来。不管的话对账会把君位清空(见 Reconcile)，全图同时无君、各国一起另立，
    // 帝国换了宗族就是改朝。这里把他落成(留在地图上的实体直接用)、设回原版 king(setKing 按读档口径，不算即位)；
    // 共主一人多国只落成一回、各国都设。落成不了、认不出的才卸下按空位。要落成的先备份存档
    private static bool _revertPending;

    private static void Revert()
    {
        var seats = new List<(Kingdom kingdom, OfficeObject office)>();
        foreach (Kingdom kingdom in World.world.kingdoms.ToList())
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild || DataMode(kingdom) || kingdom.king != null) continue;
            OfficeObject office = kingdom.GetOffice();
            if (office == null || office.actor_id <= 0) continue;
            office.meta_object = kingdom;
            office.is_local = true;
            seats.Add((kingdom, office));
        }
        if (seats.Count == 0) return;
        bool Primary(OfficeObject office) => PersonExtras.Get(office.actor_id)?.OfficeId == office.OfficeID;
        // 旧编号、落成后的新编号 → 实体(落不成记空)
        var bodies = new Dictionary<long, Actor>();
        bool backedUp = false;
        int restored = 0, vacant = 0;
        // 主位在前：落成落在主位国的都城
        foreach ((Kingdom kingdom, OfficeObject office) in seats.OrderBy(seat => Primary(seat.office) ? 0 : 1).ToList())
        {
            try
            {
                long id = office.actor_id;
                bool primary = Primary(office);
                City capital = kingdom.capital;
                bool hasCapital = capital?.data != null && !capital.isRekt();
                if (!bodies.TryGetValue(id, out Actor body))
                {
                    PersonView holder = HolderOf(office);
                    body = holder.Body;
                    // 地图上的实体：要还"在任"、任的是君位才算(原版 king 的档里空位时官职上残留的旧人不算)
                    if (body != null && !(body.IsOnOffice() && body.GetOffice()?.ThroneRealm != null)) body = null;
                    else if (body == null && holder.Exists && holder.Alive && holder.Identity != null)
                    {
                        if (!backedUp)
                        {
                            backedUp = true;
                            SaveBackups.Once(_convertRoot, "君主还原前");
                        }
                        if (hasCapital) holder.MoveTo(capital);
                        body = PersonRef.Take(holder.Identity, null, out _);
                    }
                    bodies[id] = body;
                    if (body?.data != null) bodies[body.data.id] = body;
                }
                if (body?.data == null || body.isRekt() || !body.isAlive() || body.IsWarMachine())
                {
                    ReleaseHolder(office, deceased: false);
                    vacant++;
                    continue;
                }
                if (primary && hasCapital && body.kingdom != kingdom) body.joinCity(capital);
                office.actor_id = body.data.id;
                kingdom.setKing(body, true);
                if (kingdom.king == body)
                {
                    restored++;
                    continue;
                }
                ReleaseHolder(office, deceased: false);
                vacant++;
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft] 纯数据君主落成回原版君主跳过 {kingdom.data?.name}: {exception.Message}");
            }
        }
        LogService.LogInfo($"[EmpireCraft] 纯数据君主落成回原版君主：{seats.Count} 国，设回 {restored} 国，落成不了按空位 {vacant} 国");
    }

    // 转换时不并回的君主：收藏的、镜头跟着的、名将名臣与权臣这类要角(PersonRef.Keeps)、模组谋划还要他实体的、剧本有戏的
    private static bool StaysOnMap(Actor actor) =>
        actor.isFavorite() || actor.isCameraFollowingUnit() || PersonRef.Keeps(actor) || DecisionSystem.PinsBody(actor) ||
        WorldMap.ScenarioEventSystem.IsScripted(actor);

    #endregion
}
