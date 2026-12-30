using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 虚拟族谱(无小人模式)：族谱里的人被并入人口数据时不记为死亡，而是转为"虚拟族人"——
// 仍算在世，只保留人名、出生地、受封(爵位/封号)；继承、分封、作乱等需要这个人时，
// 调用 PersonalClanIdentity.Realize() 当场在原来所在的城里落成实体(从该城背景人口里扣一人，总人口不变)。
// 虚拟族人每年按世界法则结算寿命：真实年龄开启时按本人文化的科技时代定天年(见 RealisticAgeSystem)，关闭时使用原种族寿命，
// 写入个人经历，并从所在城的背景人口里减去这一人。
public static partial class VirtualGenealogySystem
{
    // 身故方式的概率：病逝、遇刺(其余为寿终)；有爵位或封号的人遇刺的概率加倍
    private const float IllnessChance = 0.4f;
    private const float AssassinationChance = 0.08f;

    private static readonly HashSet<long> VirtualIds = new();
    private static object _world;
    private static double _lastDeathPass = -1d;

    public static void ResetWorldState()
    {
        VirtualIds.Clear();
        ClanHeads.Clear();
        FamilyRoots.ResetWorldState();
        MaidenSelection.ResetWorldState();
        Prominent.Clear();
        Magnates.Clear();
        MagnatesByCity.Clear();
        HeadQueue.Cancel();
        ResetYear();
        _paceAt = -1d;
        _yearsPerFrame = 0d;
        _world = null;
        _lastDeathPass = -1d;
    }

    // 读档后从全局族谱索引里重建虚拟族人名单
    private static void EnsureIndex()
    {
        if (ReferenceEquals(_world, World.world)) return;
        _world = World.world;
        VirtualIds.Clear();
        // 亲子年纪颠倒的先修(要赶在下面按年纪改生日之前，生日还能作证)
        int ordered = RepairAgeOrder();
        if (ordered > 0) LogService.LogInfo($"[EmpireCraft][虚拟族谱] 亲子年纪颠倒、几岁生养的改正 {ordered} 处");
        int repaired = 0;
        foreach (PersonalClanIdentity person in SpecificClanManager._globalPersonLookup.Values)
        {
            if (person == null) continue;
            if (person.is_alive && person.is_virtual) VirtualIds.Add(person.id);
            if (RepairBirthday(person)) repaired++;
        }
        if (repaired > 0) LogService.LogInfo($"[EmpireCraft][虚拟族谱] 校正生日 {repaired} 人(成年落地的人以前把落地日记成生日)");
        // 落成时年龄没设上的(以前一律从零岁算起，见 SetAge)：实体比族谱生日算出的年纪小两岁以上的，按生日改回
        int aged = 0;
        double today = World.world.getCurWorldTime();
        foreach (PersonalClanIdentity person in SpecificClanManager._globalPersonLookup.Values.ToList())
        {
            if (person == null || !person.is_alive || person.is_virtual) continue;
            Actor actor = person._actor;
            if (actor?.data == null || actor.isRekt() || !HistoryDateFormatter.TryParseTime(person.birthday, out double born) || born > today)
                continue;
            int years = Date.getYearsSince(born);
            if (years - actor.getAge() < 2) continue;
            SetAge(actor, years);
            aged++;
        }
        if (aged > 0) LogService.LogInfo($"[EmpireCraft][虚拟族谱] 落成时年龄没设上的按生日改回 {aged} 人");
        // 族谱断开的修补：在世的实体族人没记父母、原版却记着的，接回去(以前入谱只认在世的实体父母)
        int relinked = 0;
        foreach (PersonalClanIdentity person in SpecificClanManager._globalPersonLookup.Values.ToList())
        {
            if (person == null || !person.is_alive || person.is_virtual || person.father > 0 && person.mother > 0) continue;
            Actor actor = person._actor;
            if (actor?.data == null || actor.isRekt()) continue;
            if (SpecificClanManager.LinkRecordedParents(actor, person)) relinked++;
        }
        if (relinked > 0) LogService.LogInfo($"[EmpireCraft][虚拟族谱] 族谱接回父母 {relinked} 人(原版记着父母、族谱里断开的)");
        var moved = new Dictionary<long, long>();
        int maternal = SurnameInheritanceSystem.RepairMaternalClan(SpecificClanManager._globalPersonLookup.Values, moved);
        // 原版氏族与宗族不一致的君主、储君(人物档案上"氏族""宗族"对不上)跟着宗族走
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt()) continue;
            if (kingdom.RulerBody() is Actor rulerBody) SpecificClanManager.SyncVanillaClan(rulerBody);
            Actor heir = kingdom.HasHeir() ? kingdom.GetHeir() : null;
            if (heir != null) SpecificClanManager.SyncVanillaClan(heir);
        }
        if (maternal > 0)
        {
            LogService.LogInfo($"[EmpireCraft][虚拟族谱] 华夏宗族误入母亲氏族的改回父族 {maternal} 人");
            // 在位君主挪了族：国家与帝国记下的皇族跟着改，免得下次继位被当成篡位
            foreach (Kingdom kingdom in World.world.kingdoms)
            {
                // 君主按人认(没有实体的君主挪了族也要跟，见 KingdomRulers)
                PersonalClanIdentity king = kingdom?.data == null ? null : kingdom.RulerPerson().Identity;
                if (king == null || !moved.TryGetValue(king.id, out long oldClan)) continue;
                kingdom.SetSpecificClan(king._specificClan);
                Layer.Empire empire = kingdom.IsEmpire() ? kingdom.GetEmpire() : null;
                if (empire?.data != null && empire.data.empire_specific_clan == oldClan) empire.data.empire_specific_clan = king.specific_clan_id;
            }
        }
        // 宗族名与这一族历来的姓对不上的改回(见 SurnameInheritanceSystem.RepairClanNames)
        int renamed = SurnameInheritanceSystem.RepairClanNames(SpecificClanManager._specificClans);
        if (renamed > 0) LogService.LogInfo($"[EmpireCraft][虚拟族谱] 宗族名与历来的姓对不上的改回 {renamed} 支");
        int surnames = SurnameInheritanceSystem.RepairPatrilineal(SpecificClanManager._globalPersonLookup.Values);
        if (surnames > 0) LogService.LogInfo($"[EmpireCraft][虚拟族谱] 华夏宗族随错姓的改回父姓 {surnames} 人");
        int princes = PrinceLineage.Backfill(SpecificClanManager._globalPersonLookup.Values);
        if (princes > 0) LogService.LogInfo($"[EmpireCraft][虚拟族谱] 按个人经历补记藩王王号 {princes} 人");
        int princePosthumous = PrinceLineage.BackfillPosthumous(SpecificClanManager._globalPersonLookup.Values);
        if (princePosthumous > 0) LogService.LogInfo($"[EmpireCraft][虚拟族谱] 补记已故藩王谥号 {princePosthumous} 人");
        int clanSurnames = SurnameInheritanceSystem.RepairClanSurnames(SpecificClanManager._globalPersonLookup.Values);
        if (clanSurnames > 0) LogService.LogInfo($"[EmpireCraft][虚拟族谱] 华夏宗族里不姓本族姓的改回 {clanSurnames} 人");
        int vanillaNames = SpecificClanManager.SyncAllVanillaClanNames();
        if (vanillaNames > 0) LogService.LogInfo($"[EmpireCraft][虚拟族谱] 原版氏族名跟随宗族、支脉改名 {vanillaNames} 个");
    }

    // 亲子年纪的修补(用户 2026-10-26 "会出现儿子比父亲大，以及3岁就有儿子")：以前不满一岁的虚拟族人落成时年龄设不回零岁，
    // 按平民落成成了二三十岁，再并回人口就记成这个岁数；原版几岁就算成年，几岁的人也生养(现在十六岁起，见
    // RealisticAgeSystem.OldEnoughToParent)。读档时在世的人按年纪从小到大逐个和父母比，比父母小不到十六岁的：
    //   · 自己的生日对得上(按生日比父母小十六岁以上)：年纪按生日改回(落成的婴儿多半生日还是对的)；
    //   · 还比父母大：改成比父母小十八岁(至少零岁)；
    //   · 仍小不到十六岁、父母在世(几岁就生养的那一代)：父母的年纪抬到比他大十八岁；父母已故的不动。
    // 抬了年纪的父母轮到他时再和祖父母比
    private const int ParentGapYears = RealisticAgeSystem.ParentAge, FixedGapYears = 18;

    private static int RepairAgeOrder()
    {
        if (World.world == null) return 0;
        double now = World.world.getCurWorldTime();
        int fixedCount = 0;
        List<PersonalClanIdentity> living = SpecificClanManager._globalPersonLookup.Values
            .Where(person => person != null && person.is_alive && (person.father > 0 || person.mother > 0))
            .OrderBy(person => person.age).ToList();
        foreach (PersonalClanIdentity child in living)
        {
            foreach (long parentId in new[] { child.father, child.mother })
            {
                PersonalClanIdentity parent = parentId > 0 ? SpecificClanManager.getPerson(parentId) : null;
                if (parent == null || parent.id == child.id) continue;
                double parentBorn = BornTime(parent, now), childBorn = BornTime(child, now);
                if (double.IsNaN(parentBorn) || double.IsNaN(childBorn) ||
                    childBorn - parentBorn >= (ParentGapYears - 1) * 60d) continue;
                if (HistoryDateFormatter.TryParseTime(child.birthday, out double born) && born <= now &&
                    born - parentBorn >= ParentGapYears * 60d && Math.Abs(born - childBorn) > 90d)
                {
                    SetPersonAge(child, Date.getYearsSince(born), now);
                    fixedCount++;
                    continue;
                }
                if (childBorn <= parentBorn)
                {
                    SetPersonAge(child, Math.Max(0, (int)((now - parentBorn) / 60d) - FixedGapYears), now);
                    fixedCount++;
                    childBorn = BornTime(child, now);
                    if (childBorn - parentBorn >= (ParentGapYears - 1) * 60d) continue;
                }
                if (!parent.is_alive) continue;
                SetPersonAge(parent, Math.Max(0, (int)((now - childBorn) / 60d)) + FixedGapYears, now);
                fixedCount++;
            }
        }
        return fixedCount;
    }

    // 出生时间：在世有实体的看实体，虚拟族人按眼下年纪倒推，已故的看生日(没有就卒年减享年)；算不出为 NaN
    internal static double BornTime(PersonalClanIdentity person, double now)
    {
        Actor actor = person.is_alive && !person.is_virtual ? person._actor : null;
        if (actor?.data != null && person.actor_id == actor.id) return now - actor.getAge() * 60d;
        if (person.is_alive) return now - person.age * 60d;
        if (HistoryDateFormatter.TryParseTime(person.birthday, out double born)) return born;
        return person.recordedAge >= 0 && HistoryDateFormatter.TryParseTime(person.deathday, out double died)
            ? died - person.recordedAge * 60d : double.NaN;
    }

    // 改在世的人的年纪：有实体的改实体，虚拟族人改记下的年纪；生日跟着
    private static void SetPersonAge(PersonalClanIdentity person, int years, double now)
    {
        Actor actor = person.is_virtual ? null : person._actor;
        if (actor?.data != null && person.actor_id == actor.id && !actor.isRekt()) SetAge(actor, years);
        else
        {
            // 虚拟名望按"并回人口以来的整年数"每年去一成折算(VirtualRenown)：改 virtual_since 前先按眼下的名望重定底数，
            // 不然衰减从头算、名望一下子回到底数(虚拟三十年约放大二十多倍)
            if (person.is_alive && person.is_virtual) person.virtual_renown = VirtualRenown(person);
            person.recordedAge = years;
            person.virtual_since = now;
            // 族谱年纪按出生时刻算(见 birth_time)：一并改，不然改了也不作数；没记出生时刻的旧档照 recordedAge + 虚拟以来的整年数
            if (person.is_virtual) person.birth_time = BornAgo(now, years);
        }
        person.birthday = Date.getDate(now - years * 60d);
    }

    // 读档校正旧存档的生日：成年落地的人以前把落地日记成生日(见 ActorExtension.TrueBirthTime)，族谱上父母只比子女大
    // 几个月。按年龄倒推出生时间：在世有实体的看实体，虚拟族人看族谱年龄，已故的看卒年减享年；比倒推的晚一年半以上
    // 才改(虚拟族人出生时记零岁，与原版差一岁不算)。认不出的日期格式不动
    private static bool RepairBirthday(PersonalClanIdentity person)
    {
        if (!HistoryDateFormatter.TryParseTime(person.birthday, out double born)) return false;
        double expected;
        Actor actor = person.is_alive && !person.is_virtual ? person._actor : null;
        if (actor?.data != null && person.actor_id == actor.id)
            expected = actor.TrueBirthTime();
        else if (person.is_alive)
        {
            if (person.age <= 1) return false;
            expected = World.world.getCurWorldTime() - (person.age - 1) * 60d;
        }
        else
        {
            if (person.recordedAge <= 1 || !HistoryDateFormatter.TryParseTime(person.deathday, out double died)) return false;
            expected = died - (person.recordedAge - 1) * 60d;
        }
        if (born - expected <= 90d) return false;
        person.birthday = Date.getDate(expected);
        return true;
    }

    public static int Count
    {
        get
        {
            EnsureIndex();
            return VirtualIds.Count;
        }
    }

    // 并入前调用：族谱里的人转为虚拟族人，并断开与即将移除的单位的联系(之后单位移除不会把他记为死亡)
    public static void Virtualize(Actor actor, City city)
    {
        TryVirtualize(actor, city);
    }

    // Cannot remove the entity unless its existing wallet has a durable owner.
    public static bool TryVirtualize(Actor actor, City city)
    {
        if (actor?.data == null || !actor.isAlive() || World.world == null || city?.data == null || city.isRekt()) return false;
        PersonalClanIdentity person = actor?.GetPersonalIdentity();
        if (person != null && (!person.is_alive || person.is_virtual || person.actor_id != actor.id)) return false;
        EnsureIndex();
        if (person == null)
        {
            if (actor.money == 0 && actor.data.loot == 0) return true;
            CityPopulationData population = CityPopulationSystem.Get(city);
            if (population == null) return false;
            return WalletReserveTransfers.TryCapture(actor,
                population.civilian_wallet_reserve ??= new WalletReserve());
        }
        try
        {
            person.recordAllInfo();
        }
        catch
        {
            // 记录官职、爵位等附加信息失败不影响转为虚拟族人
        }
        if (string.IsNullOrWhiteSpace(person.birthplace))
            person.birthplace = city?.GetCityName() ?? actor.city?.GetCityName() ?? "";
        person.recordedAge = actor.getAge();
        // 出生时刻带上不满一年的零头(族谱年龄按它算，落成时照它设回去，见 BirthTimeOf、SetBirth)
        person.birth_time = BirthTimeOf(actor);
        if (actor.money != 0 || actor.data.loot != 0 || WalletReserveTransfers.HasAssets(person.wallet_reserve))
            if (!WalletReserveTransfers.TryCapture(actor, person.wallet_reserve ??= new WalletReserve())) return false;
        person.is_virtual = true;
        person.virtual_city_id = city?.data?.id ?? actor.city?.data?.id ?? -1L;
        person.virtual_since = World.world.getCurWorldTime();
        person.virtual_renown = Math.Max(0, actor.data.renown);
        // 上次添丁的时间跟人走(没有实体的储君、妃嫔按族谱生育，一年半一胎照算，见 RoyalHouseSystem)
        double lastBirth = PersonExtras.Get(actor.data.id)?.last_royal_birth ?? -1d;
        if (lastBirth > person.virtual_last_birth) person.virtual_last_birth = lastBirth;
        RealisticAgeSystem.CaptureNativeLifetime(actor, person);
        actor.RemovePersonalIdentity();
        VirtualIds.Add(person.id);
        return true;
    }

    // 落成实体：在原来所在的城(城没了就找同文化、同物种还有人的城)生成一人，套上族人的名字、性别、文化，
    // 并把族谱身份接回这个单位
    // 试着落成：按顺序落成候选人，第一个合格的留下。原是虚拟族人、落成后又不合格的当场并回人口——
    // 以前"挑一个成年皇子""挑一个声望够的子女"会把前面不合格的(多是孩子)全部落成并一直留在地图上，
    // 皇族子女又算要紧贵族不会被并入，每查一次就多一批实体。最多试 maxRealized 个虚拟族人
    public static Actor RealizeFirst(IEnumerable<PersonalClanIdentity> candidates, Func<Actor, bool> accept,
        int maxRealized = 6)
    {
        if (candidates == null) return null;
        int realized = 0;
        foreach (PersonalClanIdentity person in candidates)
        {
            if (person == null || !person.is_alive) continue;
            bool wasVirtual = person.is_virtual;
            if (wasVirtual && realized >= maxRealized) continue;
            Actor actor = person.Realize();
            if (wasVirtual) realized++;
            if (actor != null && (accept == null || accept(actor))) return actor;
            if (wasVirtual) Unrealize(actor);
        }
        return null;
    }

    // 落成所有合格者；原是虚拟族人又不合格的当场并回人口
    public static List<Actor> RealizeAll(IEnumerable<PersonalClanIdentity> candidates, Func<Actor, bool> accept)
    {
        var result = new List<Actor>();
        if (candidates == null) return result;
        foreach (PersonalClanIdentity person in candidates)
        {
            if (person == null || !person.is_alive) continue;
            bool wasVirtual = person.is_virtual;
            Actor actor = person.Realize();
            if (actor != null && (accept == null || accept(actor))) result.Add(actor);
            else if (wasVirtual) Unrealize(actor);
        }
        return result;
    }

    // 虚拟族人眼下的名望：并回人口时的名望，按在人口里过了几年每年去一成(虚拟时没有身份年入)
    public static int VirtualRenown(PersonalClanIdentity person)
    {
        if (person == null || person.virtual_renown <= 0) return 0;
        double years = person.virtual_since >= 0d && World.world != null ? Math.Max(0d, Date.getYearsSince(person.virtual_since)) : 0d;
        return (int)Math.Round(person.virtual_renown * Math.Pow(1d - RenownSystem.Decay, Math.Min(years, 200d)));
    }

    // 并回人口：刚落成、用不上的人(落成后复核不过、或要办的事没办成)当场并回所在城的人口，转回虚拟族人。
    // 君主、城主不并。只给刚为这件事落成的人用(地图上本来就有的人别传进来)
    public static void Unrealize(Actor actor)
    {
        if (actor?.data == null || actor.isRekt() || !actor.isAlive() || actor.isKing() || actor.isCityLeader()) return;
        City home = actor.city;
        if (home != null) CityPopulationSystem.DisbandIntoPopulation(actor, home);
    }

    public static Actor Realize(PersonalClanIdentity person)
    {
        if (person == null || !person.is_alive || World.world == null) return person?._actor;
        // An interrupted removal can leave the original entity alive. Reattach
        // it instead of spawning a second entity for the same person.
        if (person.is_virtual && person._actor?.data != null && person._actor.isAlive())
            CancelVirtualization(person._actor, person);
        if (!person.is_virtual)
        {
            Actor existing = person._actor;
            RestoreStoredWallet(existing);
            return existing;
        }
        EnsureIndex();
        City city = FindHomeCity(person);
        if (city == null) return null;
        Actor actor = CityPopulationSystem.SpawnPerson(city, person.species, person.culture);
        if (actor?.data == null) return null;
        if (!string.IsNullOrWhiteSpace(person.given_name)) actor.SetFirstName(person.given_name);
        // 族谱没记姓的(旧档)：按名字里的姓、宗族名补上，不留落成时随手起的姓
        if (string.IsNullOrWhiteSpace(person.surname)) person.surname = SurnameInheritanceSystem.SurnameOf(person);
        if (!string.IsNullOrWhiteSpace(person.surname)) actor.SetFamilyName(person.surname);
        if (!string.IsNullOrWhiteSpace(person.name)) actor.data.name = person.name;
        actor.data.sex = person.sex;
        int age = person.age;
        long previousActorId = person.actor_id;
        int renown = VirtualRenown(person);
        actor.SetPersonalIdentity(person);
        // 官身跟人走：并回人口时留着的品级、功勋政绩、科名接回来(见 PersonExtras)
        // 人物表条目的编号(多数就是族谱记的旧编号；建条目时旧编号被占、另取了号的不一样——按人任官的扩展数据是按条目编号放的)
        long recordId = People.OfIdentity(person.id)?.id ?? -1L;
        PersonExtras.Inherit(previousActorId, actor);
        if (recordId > 0 && recordId != previousActorId && recordId != actor.id) PersonExtras.Inherit(recordId, actor);
        // 人物表条目当场跟到新编号(以前等按实体同步，落成后当场并回的人条目留在旧编号，按人认不出他在任，见 People.Rekey)
        People.Rekey(person, actor);
        if (!string.IsNullOrWhiteSpace(person.given_name) && !string.IsNullOrWhiteSpace(person.surname))
        {
            if (string.IsNullOrWhiteSpace(person.name)) actor.GetModName().SetName(actor);
            else actor.GetModName().RepairOrder(actor);
        }
        if (person.virtual_immortal) actor.addTrait("immortal");
        person.actor_id = actor.id;
        person.is_virtual = false;
        person.recordedAge = age;
        person.virtual_since = -1d;
        SpecificClanManager._actorToPersonLookup[actor.id] = person;
        VirtualIds.Remove(person.id);
        WalletReserveTransfers.Restore(actor, person.wallet_reserve);
        actor.data.renown = Math.Max(actor.data.renown, renown);
        person.virtual_renown = 0;
        // 按族谱添过丁的(虚拟储君、虚拟妃嫔)：一年半一胎接着算
        if (person.virtual_last_birth >= 0d)
        {
            ActorExtension.ActorExtraData extra = actor.GetOrCreate();
            if (person.virtual_last_birth > extra.last_royal_birth) extra.last_royal_birth = person.virtual_last_birth;
            person.virtual_last_birth = -1d;
        }
        // 年龄与族谱卡片一致(记着出生时刻的连不满一年的零头一起设回，反复并回落成不再越活越慢)；与有实体的亲人重新接上原版的家庭关系
        if (!SetBirth(actor, person.birth_time)) SetAge(actor, age);
        RestoreFamilyTies(actor, person, previousActorId);
        // 原版氏族跟着族谱的宗族走(接回家庭关系时可能随了别的氏族)
        SpecificClanManager.SyncVanillaClan(actor);
        // 并回人口时交出的恩赏爵位(没实体时受封的安乐公等)：帝国还记在他名下的接回(见 Empire.ReattachHonoraryPeerages)
        EmpireCraft.Scripts.Layer.Empire.ReattachHonoraryPeerages(actor, person.id);
        return actor;
    }

    // Reuse the existing census pass in either population mode. A previously full
    // wallet can receive its remaining owned balance when space becomes available.
    public static void RestoreStoredWallet(Actor actor)
    {
        PersonalClanIdentity person = actor?.GetPersonalIdentity();
        if (person?.is_alive == true && !person.is_virtual && person.actor_id == actor.id && actor.isAlive())
            WalletReserveTransfers.Restore(actor, person.wallet_reserve);
    }

    public static void CancelVirtualization(Actor actor, PersonalClanIdentity person)
    {
        if (actor?.data == null || !actor.isAlive() || person == null || !person.is_alive ||
            person.actor_id != actor.id) return;
        actor.SetPersonalIdentity(person);
        person.is_virtual = false;
        person.virtual_since = -1d;
        VirtualIds.Remove(person.id);
        RestoreStoredWallet(actor);
    }

    // Only the reserve is inherited here. Native money/loot on a dying entity
    // remains under native combat/removal rules and must not be copied twice.
    public static void SettleStoredEstate(PersonalClanIdentity person)
    {
        if (person == null || !WalletReserveTransfers.HasAssets(person.wallet_reserve)) return;
        List<(ClanRelation rel, PersonalClanIdentity id)> relations = SpecificClanManager.FindAllRelations(person);
        PersonalClanIdentity Choose(IEnumerable<PersonalClanIdentity> candidates) => candidates
            .Where(candidate => candidate != null && candidate.CanHeir(person))
            .OrderByDescending(candidate => candidate.age >= HeadMinAge)
            .ThenByDescending(candidate => candidate.age).ThenBy(candidate => candidate.id).FirstOrDefault();
        PersonalClanIdentity heir = null;
        foreach (ClanRelation[] priority in HeirPriority)
        {
            heir = Choose(relations.Where(pair => priority.Contains(pair.rel)).Select(pair => pair.id));
            if (heir != null) break;
        }
        heir ??= Choose(relations.Select(pair => pair.id));
        heir ??= Choose(person._specificClan?.SnapshotPeople() ?? Array.Empty<PersonalClanIdentity>());
        // No eligible heir (or no room in its long account): keep an unclaimed
        // estate on the deceased identity; pruning protects this record.
        if (heir == null || !WalletReserveTransfers.TryMove(person.wallet_reserve,
                heir.wallet_reserve ??= new WalletReserve())) return;
        if (!heir.is_virtual) RestoreStoredWallet(heir._actor);
    }

    private static void PreserveDispersedWallet(PersonalClanIdentity person)
    {
        if (!WalletReserveTransfers.HasAssets(person?.wallet_reserve)) return;
        City city = person.virtual_city_id > 0 ? World.world.cities.get(person.virtual_city_id) : null;
        if (city?.data == null || city.isRekt()) return;
        CityPopulationData population = CityPopulationSystem.Get(city);
        if (population == null) return;
        WalletReserveTransfers.TryMove(person.wallet_reserve,
            population.civilian_wallet_reserve ??= new WalletReserve());
    }

    #region 落成后的年龄与家庭关系
    // 年龄(created_time、age_overgrowth)与父母(parent_id_1/2)在原版是属性：以前按字段名反射找不到，落成的人一律从零岁算起
    // (成年的皇子落成后五岁就有子女，继位的新君记成一岁、被当成幼帝设辅政)，也没接上父母。改为直接读写属性；
    // 原版的家庭、配偶方法仍按反射找，找不到的部分跳过

    private static bool _vanillaResolved;
    private static global::System.Reflection.MethodInfo _setFamily;
    private static global::System.Reflection.MethodInfo _setLover;

    private static void ResolveVanilla(Actor actor)
    {
        if (_vanillaResolved) return;
        _vanillaResolved = true;
        _setFamily = HarmonyLib.AccessTools.GetDeclaredMethods(typeof(Actor))
            .FirstOrDefault(method => method.Name == "setFamily" && method.GetParameters().Length >= 1 &&
                                      method.GetParameters()[0].ParameterType == typeof(Family) &&
                                      method.GetParameters().Skip(1).All(parameter => parameter.HasDefaultValue));
        _setLover = HarmonyLib.AccessTools.GetDeclaredMethods(typeof(Actor))
            .FirstOrDefault(method => method.Name == "setLover" && method.GetParameters().Length >= 1 &&
                                      method.GetParameters()[0].ParameterType == typeof(Actor) &&
                                      method.GetParameters().Skip(1).All(parameter => parameter.HasDefaultValue));
        LogService.LogInfo($"[EmpireCraft][虚拟族谱] 家庭={(_setFamily != null ? "可用" : "不可用")} " +
                           $"配偶={(_setLover != null ? "可用" : "不可用")}");
    }

    private static object[] Args(global::System.Reflection.MethodInfo method, object first) =>
        method.GetParameters().Select((parameter, index) => index == 0 ? first : parameter.DefaultValue).ToArray();

    // 把单位的年龄调到 target：优先改"额外年龄"，否则把出生时间往前推(按实际 getAge() 结果二分查找，不依赖每年秒数)。
    // 零岁也要设：不满一岁的虚拟族人落成时，以前跳过零岁，按平民落成成了二三十岁(见 CityPopulationSystem.SpawnFromGroup)，
    // 再并回人口就记成这个岁数，族谱里儿子比父亲还大(用户 2026-10-26)
    public static void SetAge(Actor actor, int target)
    {
        if (actor?.data == null || target < 0) return;
        try
        {
            // 原版年龄 = 出生至今的年数 + 额外年龄
            actor.data.age_overgrowth += target - actor.getAge();
            if (actor.getAge() == target) return;
            double born = actor.data.created_time;
            double step = 1d;
            int guard = 0;
            actor.data.created_time = born - step;
            while (actor.getAge() < target && guard++ < 60)
            {
                step *= 2d;
                actor.data.created_time = born - step;
            }
            double low = 0d, high = step;
            for (int i = 0; i < 50; i++)
            {
                double mid = (low + high) / 2d;
                actor.data.created_time = born - mid;
                if (actor.getAge() >= target) high = mid;
                else low = mid;
            }
            actor.data.created_time = born - high;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][虚拟族谱] 同步年龄失败: {exception.Message}");
        }
        finally
        {
            RefreshAgeState(actor);
        }
    }

    // 族谱记的出生时刻(PersonalClanIdentity.birth_time)：原版年龄 = 出生至今的整年数 + 额外年龄，取 created_time 减去额外年龄，
    // 族谱按它算出的年纪(出生至今的整年数)就等于实体的 getAge()，并回人口时不长不短、不丢零头。
    // (ActorExtension.TrueBirthTime 少减一年：原版新生儿额外年龄为 1，那是生日的写法；按它算族谱年纪会比实体小一岁)
    public static double BirthTimeOf(Actor actor) =>
        actor?.data == null ? -1d : actor.data.created_time - actor.data.age_overgrowth * 60d;

    // 族谱里凭空出生、入谱的人(添丁、过继、补记子孙、新人入谱、剧本入谱)：years 岁、再早 extra 秒出生的出生时刻。
    // 多减一点点：整岁的出生时刻经浮点相减可能差一丝，算成少一岁
    public static double BornAgo(double now, int years, double extra = 0d) =>
        now - Math.Max(0, years) * 60d - Math.Max(0d, extra) - 0.01d;

    // 落成时按族谱记的出生时刻设新实体的年龄：created_time 设成出生时刻、额外年龄归零，getAge() 正好等于族谱年纪，零头接着走。
    // 没记(旧档、旧写法，-1)、或记的时刻在今天之后的返回 false，照族谱年纪设(SetAge)
    public static bool SetBirth(Actor actor, double birthTime)
    {
        if (actor?.data == null || birthTime < 0d || World.world == null || birthTime > World.world.getCurWorldTime()) return false;
        try
        {
            actor.data.created_time = birthTime;
            actor.data.age_overgrowth = 0;
            return true;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][虚拟族谱] 按出生时刻设年龄失败: {exception.Message}");
            return false;
        }
        finally
        {
            RefreshAgeState(actor);
        }
    }

    public static void RefreshAgeState(Actor actor)
    {
        try
        {
            if (actor?.data != null && !actor.isRekt()) actor.calcAgeStates();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][虚拟族谱] 刷新成年状态失败: {exception.Message}");
        }
    }

    private static Actor RealActor(long identityId)
    {
        PersonalClanIdentity relative = identityId > 0 ? SpecificClanManager.getPerson(identityId) : null;
        if (relative == null || !relative.is_alive || relative.is_virtual) return null;
        Actor actor = relative._actor;
        return actor?.data != null && !actor.isRekt() && actor.isAlive() ? actor : null;
    }

    // 只接回与有实体的人之间的关系：父母、子女、配偶，以及他们所在的原版氏族与家庭
    private static void RestoreFamilyTies(Actor actor, PersonalClanIdentity person, long previousActorId)
    {
        try
        {
            Actor father = RealActor(person.father);
            Actor mother = RealActor(person.mother);
            Actor spouse = RealActor(person.lover.identity);
            List<Actor> children = (person.children ?? new List<long>()).Select(RealActor)
                .Where(child => child != null).ToList();

            // 亲子：新单位记上父母(父母已不在世也按原来的单位 id 记，族谱照样能查到)；子女那边原来指向旧单位的改指新单位
            long fatherId = SpecificClanManager.getPerson(person.father)?.actor_id ?? -1L;
            long motherId = SpecificClanManager.getPerson(person.mother)?.actor_id ?? -1L;
            if (fatherId > 0) actor.data.parent_id_1 = fatherId;
            if (motherId > 0) actor.data.parent_id_2 = motherId;
            if (previousActorId > 0)
                foreach (Actor child in children)
                {
                    if (child.data.parent_id_1 == previousActorId) child.data.parent_id_1 = actor.id;
                    if (child.data.parent_id_2 == previousActorId) child.data.parent_id_2 = actor.id;
                }

            // 氏族：随父亲；父亲不在了随本宗族里有实体的族人(以前接着就随了在世的母亲，皇子落成后进了母亲的氏族)，
            // 再其次子女、配偶(嫁入的)、母亲
            Clan clan = father?.clan ??
                        person._specificClan?.AllAliveMembers.Where(member => member != actor).Select(member => member.clan)
                            .FirstOrDefault(found => found != null) ??
                        children.Select(child => child.clan).FirstOrDefault(found => found != null) ??
                        (person.is_main ? null : spouse?.clan) ?? mother?.clan;
            if (clan != null && actor.clan != clan) actor.setClan(clan);

            // 配偶：对方有实体、还没有别的伴侣时重新结为伴侣，并进入对方的家庭
            if (spouse != null && _setLover != null && (spouse.lover == null || spouse.lover.isRekt()))
            {
                _setLover.Invoke(actor, Args(_setLover, spouse));
                if (spouse.lover != actor) _setLover.Invoke(spouse, Args(_setLover, actor));
            }
            // 家庭：配偶的家庭，其次(未成年时)父母的家庭，再次子女的家庭
            Family family = spouse?.family ?? (actor.isAdult() ? null : father?.family ?? mother?.family) ??
                            children.Select(child => child.family).FirstOrDefault(found => found != null);
            if (family != null && _setFamily != null && actor.family != family)
                _setFamily.Invoke(actor, Args(_setFamily, family));
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][虚拟族谱] 接回家庭关系失败: {exception.Message}");
        }
    }

    #endregion

    private static City FindHomeCity(PersonalClanIdentity person)
    {
        City home = person.virtual_city_id > 0 ? World.world.cities.get(person.virtual_city_id) : null;
        if (home?.data != null && !home.isRekt() && home.kingdom != null) return home;
        // 原来的城没了：找同文化、同物种的城，人口最多的优先
        City best = null;
        float bestScore = -1f;
        foreach (City city in World.world.cities)
        {
            if (city?.data == null || city.isRekt() || city.kingdom == null) continue;
            float score = CityPopulationSystem.GetTotal(city);
            if (CultureService.GetMainCulture(city) == person.culture) score += 10000f;
            if (score > bestScore)
            {
                bestScore = score;
                best = city;
            }
        }
        return best;
    }

    // 每年结算一次虚拟族人的身故、整理一遍族谱(由 CityPopulationSystem 每帧调用，年度到期才做)。
    // 这两条线隔帧轮流，一条没活时当帧让给另一条，谁排在谁前面都会把后面的饿死：
    //   · 以前瘦身排在身故前面，族谱大、游戏开得快时瘦身一轮做不完一年，做完又到期重来，身故检查轮不上，几十年才碰巧做一回
    //     (用户 10-30 转群友截图：族人一两百岁、五百岁才寿终正寝；盛唐存档 237 年，在世的虚拟族人五百多个过了百岁，
    //     身故隔几十年成批来一回)；
    //   · 后来身故排最前又反过来：帧慢时身故一轮就要占掉一年的大半甚至全部，做完又到期，族长检查、瘦身排不上。
    //     11-02 那局 1 万多虚拟族人、均帧两百毫秒，瘦身在世界时间 17800 之后再没做过，宗族从 1.2 万涨到 3.2 万，
    //     族谱身份从 4.8 万涨到 14.9 万(存档 186 MB，族谱占 139 MB)，19458 个全死的宗族一直没人管
    public static void Tick()
    {
        if (World.world == null) return;
        EnsureIndex();
        double now = World.world.getCurWorldTime();
        _upkeepTurn = !_upkeepTurn;
        if (_upkeepTurn && TickUpkeep(now)) return;
        if (TickDeaths(now)) return;
        if (!_upkeepTurn) TickUpkeep(now);
    }

    // 身故一线；这一帧做了事返回 true
    private static bool TickDeaths(double now)
    {
        // 上一轮还没办完：接着分帧做(见 VirtualGenealogySystem.Year)
        if (_step != YearStep.Idle)
        {
            TickRound(YearBudget);
            return true;
        }
        // 族谱还没载入(读档途中)不算一轮
        if (SpecificClanManager._globalPersonLookup.Count > 0 &&
            (_lastDeathPass < 0d || now < _lastDeathPass || Date.getYearsSince(_lastDeathPass) >= 1))
        {
            double last = _lastDeathPass;
            _lastDeathPass = now;
            // 名单每年按族谱重点一遍：读档时族谱还没进来、别处转成虚拟族人没登记的，以前一辈子不查身故
            RebuildVirtualIds();
            if (VirtualIds.Count > 0)
            {
                StartYear(now, last);
                TickRound(YearBudget);
                return true;
            }
        }
        return false;
    }

    // 年结走一段；办完就接着检查各宗族的族长(瘦身做到一半的先让它做完，族长今年不查)
    private static void TickRound(double budget)
    {
        if (!TickYear(budget) || !CityPopulationSystem.AbstractPopulationEnabled || HeadQueue.Active || PruneQueue.Active) return;
        ComputeMagnates();
        HeadQueue.Start(SpecificClanManager._specificClans.Where(clan => clan != null).Select(clan => clan.id).ToList());
    }

    // 族长检查、族谱瘦身一线；这一帧做了事返回 true
    private static bool TickUpkeep(double now)
    {
        if (HeadQueue.Active)
        {
            HeadQueue.Tick();
            return true;
        }
        if (PruneQueue.Active)
        {
            if (PruneQueue.Tick()) FinishPrune();
            return true;
        }
        // 世界还没载入完(宗族列表是空的)时不算一轮，免得开局空跑一次就要等一年
        if (SpecificClanManager._specificClans.Count > 0 &&
            (_lastPrunePass < 0d || now < _lastPrunePass || Date.getYearsSince(_lastPrunePass) >= 1))
        {
            _lastPrunePass = now;
            PrunedClans.Clear();
            _prunedPeople = 0;
            _trimmedRecords = 0;
            _thinnedClans = 0;
            CollectHistoryActors();
            PruneQueue.Start(SpecificClanManager._specificClans.Where(clan => clan != null).Select(clan => clan.id).ToList());
            return true;
        }
        return false;
    }

    private static void RebuildVirtualIds()
    {
        VirtualIds.Clear();
        foreach (PersonalClanIdentity person in SpecificClanManager._globalPersonLookup.Values)
            if (person != null && person.is_alive && person.is_virtual) VirtualIds.Add(person.id);
    }

    #region 族谱瘦身
    // 族谱里绝大多数是早已绝嗣的一人小宗族(以前每生成一个人就立一个宗族)和死者的生平记录，
    // 存档几百 MB、内存几 GB、自动存档一卡一秒多。每年分帧整理一次：
    //   - 死者的生平只留第一条和最后两条(出生、晚年、身故)；
    //   - 绝嗣满 ExtinctYears 年的小宗族(不超过 SmallClanSize 人)整族从族谱里删掉，但以下的保留：
    //     称过帝(有历史帝号)、是某个帝国的皇族、族人里有人封过爵/做过官/有过头衔、族人是在世者的父母或配偶。
    private const int ExtinctYears = 30;
    private const int SmallClanSize = 3;
    private const int KeepHistoryHead = 1;
    private const int KeepHistoryTail = 2;
    private const int KeepHistoryMajor = 4;
    private static readonly EmpireCraft.Scripts.HelperFunc.FrameBudgetQueue<long> PruneQueue =
        new(1.5d, PruneClan, "族谱瘦身");
    private static readonly HashSet<long> PrunedClans = new();
    private static double _lastPrunePass = -1d;
    private static bool _upkeepTurn;
    private static int _prunedPeople, _trimmedRecords, _thinnedClans;

    // 绝嗣满百年的宗族只留要人(用户 2026-10-27 问答选"灭绝百年的只留要人"：存档 154MB，族谱占 112MB，3.37 万个宗族里
    // 3.01 万个已绝嗣，读档、自动存档、读完那一下回收都跟它走)：
    //   · 要人：做过君主、朝官或有自己地盘的一方诸侯，有爵位、头衔、谥号、王号的，名将名臣、史书(帝国史、在位记录)里提到的人、还有家产的，
    //     连同他们在本族的祖先(父母一路往上，世系图、列传不断)；有要人的宗族连始祖也留(宗族的文化按始祖认)；
    //   · 只做过普通地方官的不算(用户 2026-11-03 选"收窄要人"，见 LocalOfficeKeys)：11-02 那局 3.25 万个宗族里 2.9 万个是一人宗族，
    //     多半是死去的市长、州长，一个都销不了；收窄后一轮能销 1.76 万族，族谱从 139 MB 减到约 69 MB；
    //   · 子女在别的宗族的(分出去的支脉、嫁出去的女儿)也留，连同祖先——别的宗族的世系从这里接上来；
    //   · 其余族人从族谱里删去；留下的人生平只留大事、不留罪案；一个要人都没有、没称过帝、也没有分出去的支脉的宗族整族销户
    private const int CenturyYears = 100;
    private static readonly HashSet<long> HistoryActors = new();
    private static readonly HashSet<long> ParentClans = new();
    private static readonly HashSet<string> LocalOfficeTitles = new();

    // 普通地方官的官称：各政体 OfficialType.csv 里城一级和省一级行政区的长官。族谱只记了官名字符串(地名+官称，见 OfficeObject.SetActor)，只能按官称认。
    // 没列的都还算要人：君主、朝官，有自己地盘的节度使、大名、总督、封建领主、羁縻土官，部落酋长(酋长也是阿拉伯酋长国的君主称号)
    private static readonly string[] LocalOfficeKeys =
    {
        "Arabic_officiallevel_5", "Arabic_officiallevel_7",
        "Bakufu_officiallevel_7", "Bakufu_officiallevel_8",
        "ClassicalRepublic_officiallevel_2", "ClassicalRepublic_officiallevel_3",
        "Colonial_officiallevel_2", "Company_officiallevel_2",
        "Feudalism_officiallevel_8",
        "LvLing_officiallevel_7", "LvLing_officiallevel_7_han", "LvLing_officiallevel_7_ming", "LvLing_officiallevel_7_japan",
        "LvLing_officiallevel_8", "LvLing_officiallevel_8_han", "LvLing_officiallevel_8_tang", "LvLing_officiallevel_8_ming",
        "LvLing_officiallevel_8_fu_tang", "LvLing_officiallevel_8_fu_ming", "LvLing_officiallevel_8_japan",
        // 藩国朝堂的地方官(见 DynastyNaming.VassalKey)；琉球的按司是有地盘的领主，不列
        "LvLing_officiallevel_7_korea_han", "LvLing_officiallevel_7_korea_tang", "LvLing_officiallevel_7_korea_ming", "LvLing_officiallevel_7_viet_tang",
        "LvLing_officiallevel_7_viet_ming", "LvLing_officiallevel_8_korea_han", "LvLing_officiallevel_8_korea_tang", "LvLing_officiallevel_8_korea_ming",
        "LvLing_officiallevel_8_viet_tang", "LvLing_officiallevel_8_viet_ming", "LvLing_officiallevel_8_ryukyu",
        "Modern_officiallevel_5", "Modern_officiallevel_6",
        "NomadFeudalism_officiallevel_3", "NomadFeudalism_officiallevel_5",
        "Transmigrant_officiallevel_3", "Transmigrant_officiallevel_4", "Transmigrant_officiallevel_4_zone",
        "YouMu_officiallevel_4", "YouMu_officiallevel_4_aztec", "YouMu_officiallevel_4_ojibwe",
        "YouMu_officiallevel_5", "YouMu_officiallevel_5_aztec", "YouMu_officiallevel_5_ojibwe",
        "YouMu_officiallevel_6", "YouMu_officiallevel_6_aztec", "YouMu_officiallevel_6_ojibwe",
        "ZhouFeudalism_officiallevel_9", "ZhouFeudalism_officiallevel_9_zhou",
        "ZhouFeudalism_officiallevel_9_spring", "ZhouFeudalism_officiallevel_9_warring", "ZhouFeudalism_officiallevel_9_chu", "ZhouFeudalism_officiallevel_9_qi",
        "LvLing_officiallevel_8_chu_state", "LvLing_officiallevel_8_qi_state", "LvLing_officiallevel_8_jin_state", "LvLing_officiallevel_8_lu_state",
        "ZhouFeudalism_officiallevel_9_jin_spring", "ZhouFeudalism_officiallevel_9_lu"
    };

    // 史书与在位记录里提到的人(按单位 id)：每轮瘦身开始时收一遍；官称跟着当前语言，也在这时取
    private static void CollectHistoryActors()
    {
        LocalOfficeTitles.Clear();
        foreach (string key in LocalOfficeKeys)
            if (LM.Has(key)) LocalOfficeTitles.Add(LM.Get(key));
        ParentClans.Clear();
        foreach (SpecificClan clan in SpecificClanManager._specificClans)
            if (clan != null && clan.parent_clan_id >= 0) ParentClans.Add(clan.parent_clan_id);
        HistoryActors.Clear();
        foreach (List<EmpireCraftHistory> list in ModClass.ALL_HISTORY_DATA?.Values ?? Enumerable.Empty<List<EmpireCraftHistory>>())
        foreach (EmpireCraftHistory history in list ?? new List<EmpireCraftHistory>())
        foreach (HistoryDescription description in history?.descriptions ?? new List<HistoryDescription>())
            if (description != null && description.actor_id > 0) HistoryActors.Add(description.actor_id);
        if (ModClass.EMPIRE_MANAGER == null) return;
        foreach (EmpireCraft.Scripts.Layer.Empire empire in ModClass.EMPIRE_MANAGER)
        foreach (RegnalRecord record in empire?.data?.regnal_records ?? new List<RegnalRecord>())
            if (record != null && record.actor_id > 0) HistoryActors.Add(record.actor_id);
    }

    // 爵位记成"文化_等级"，没有爵位的也有值(peerages_6)
    private static bool HasPeerage(PersonalClanIdentity person) =>
        !string.IsNullOrEmpty(person.PeeragesLevel) && !person.PeeragesLevel.EndsWith("peerages_6", StringComparison.Ordinal);

    // 朝官记成"国号 | 官名"；还没挂回所属城的地方官也这样记(官名就是官称本身)，所以带竖线的要整个官名对得上才算地方官
    private static bool IsLocalOffice(string office)
    {
        int bar = office.LastIndexOf('|');
        if (bar >= 0) return LocalOfficeTitles.Contains(office.Substring(bar + 1).Trim());
        foreach (string title in LocalOfficeTitles)
            if (office.EndsWith(title, StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool HeldHighOffice(PersonalClanIdentity person)
    {
        string office = string.IsNullOrEmpty(person.officeName) ? person.fullOfficeName : person.officeName;
        return !string.IsNullOrEmpty(office) && !IsLocalOffice(office);
    }

    private static bool Notable(PersonalClanIdentity person) =>
        HasPeerage(person) || HeldHighOffice(person) || person.ownedTitleNames?.Count > 0 ||
        !string.IsNullOrEmpty(person.posthumous_name) || !string.IsNullOrEmpty(person.prince_title) ||
        !string.IsNullOrEmpty(person.princess_place) ||
        person.actor_id > 0 && (HistoryActors.Contains(person.actor_id) || FamousTalentSystem.OfActorId(person.actor_id) != null) ||
        WalletReserveTransfers.HasAssets(person.wallet_reserve);

    // 子女在别的宗族、或配偶子女还在世：别处的世系从这里接上来
    private static bool LinksOut(PersonalClanIdentity person, SpecificClan clan)
    {
        if (person.lover.identity > 0 && SpecificClanManager.getPerson(person.lover.identity)?.is_alive == true) return true;
        foreach (long id in person.children ?? new List<long>())
            if (SpecificClanManager.getPerson(id) is PersonalClanIdentity child && (child.specific_clan_id != clan.id || child.is_alive))
                return true;
        return false;
    }

    // 还有后人的宗族也清去世满百年的(用户 2026-12-13 定，规矩同绝嗣百年)：以前绝嗣才清，核心跑到一千四百多年时族谱 334 万人、
    // 在世的只有 30 万，存档 3.9 GB。在世的、去世不满百年的、要人都留，连同他们在本族的祖先；其余旁支删去。
    // 各宗族错开，每 LivingThinYears 年轮到一次
    private const int LivingThinYears = 10;
    private static readonly Dictionary<long, int> LivingThinDue = new();
    private static object _livingThinWorld;

    private static void ThinLiving(SpecificClan clan, PersonalClanIdentity[] people)
    {
        if (people.Length <= SmallClanSize) return;
        if (!ReferenceEquals(_livingThinWorld, World.world?.map_stats))
        {
            _livingThinWorld = World.world?.map_stats;
            LivingThinDue.Clear();
        }
        int year = Date.getCurrentYear();
        if (!LivingThinDue.TryGetValue(clan.id, out int due) || due > year + LivingThinYears)
            LivingThinDue[clan.id] = due = year + (int)(clan.id % LivingThinYears);
        if (year < due) return;
        LivingThinDue[clan.id] = year + LivingThinYears;
        ThinCentury(clan, people, person => !person.is_alive && DiedYear(person) is int died && year - died >= CenturyYears);
    }

    private static readonly Regex DeathYear =
        new(@"([\d,]+)\s*年|,\s*([\d,]+)\s*$", RegexOptions.Compiled);

    // 卒年：记的日期有时不带日("475年6月")，只认年份；认不出返回 null(当作不满百年，不删)
    private static int? DiedYear(PersonalClanIdentity person)
    {
        if (string.IsNullOrEmpty(person.deathday)) return null;
        Match match = DeathYear.Match(person.deathday);
        if (!match.Success) return null;
        string text = match.Groups[match.Groups[1].Success ? 1 : 2].Value.Replace(",", "");
        return int.TryParse(text, out int year) ? year : null;
    }

    // 只留要人与他们在本族的祖先；返回是否整族都可以销户。old：哪些人算去世已久，不给就是全族(绝嗣百年)
    private static bool ThinCentury(SpecificClan clan, PersonalClanIdentity[] people, Func<PersonalClanIdentity, bool> old = null)
    {
        var byId = new Dictionary<long, PersonalClanIdentity>();
        var recent = new HashSet<long>();
        foreach (PersonalClanIdentity person in people)
        {
            if (person == null) continue;
            byId[person.id] = person;
            if (old != null && !old(person)) recent.Add(person.id);
        }
        if (recent.Count == byId.Count && old != null) return false;
        var keep = new HashSet<long>();
        var queue = new Queue<PersonalClanIdentity>();
        foreach (PersonalClanIdentity person in byId.Values)
            if ((recent.Contains(person.id) || Notable(person) || LinksOut(person, clan)) && keep.Add(person.id)) queue.Enqueue(person);
        bool dynasty = clan.HasHistoryEmpire() || !string.IsNullOrEmpty(clan.empire_name) || ParentClans.Contains(clan.id) ||
                       FamilyRoots.Fallen(clan) || GentrySystem.IsLanded(clan);
        // 世家历代宗子一代不缺地留着(世系表、千年家谱照着画)
        foreach (HouseHead head in clan.house?.heads ?? new List<HouseHead>())
            if (byId.TryGetValue(head.identity, out PersonalClanIdentity chief) && keep.Add(chief.id)) queue.Enqueue(chief);
        // 旧族一个要人都没有的，留最近的一位，后人从他往下接
        if (dynasty && keep.Count == 0 && byId.Count > 0)
        {
            PersonalClanIdentity last = byId.Values.OrderByDescending(person => person.generation).ThenByDescending(person => person.id).First();
            keep.Add(last.id);
            queue.Enqueue(last);
        }
        if (keep.Count == 0 && !dynasty) return true;
        if (byId.TryGetValue(clan.founder, out PersonalClanIdentity founder) && keep.Add(founder.id)) queue.Enqueue(founder);
        while (queue.Count > 0)
        {
            PersonalClanIdentity person = queue.Dequeue();
            foreach (long parent in new[] { person.father, person.mother })
                if (parent > 0 && byId.TryGetValue(parent, out PersonalClanIdentity ancestor) && keep.Add(ancestor.id)) queue.Enqueue(ancestor);
        }
        int removed = 0;
        foreach (PersonalClanIdentity person in byId.Values)
        {
            if (recent.Contains(person.id)) continue;
            if (keep.Contains(person.id))
            {
                // 留下的人：生平只留大事，不留罪案
                if (person.personal_history != null)
                {
                    int before = person.personal_history.Count;
                    person.personal_history.RemoveAll(record => record == null || !record.major);
                    _trimmedRecords += before - person.personal_history.Count;
                }
                person.crime_records?.Clear();
                continue;
            }
            clan.removeActor(person);
            removed++;
        }
        if (removed > 0) _thinnedClans++;
        _prunedPeople += removed;
        return false;
    }

    private static void PruneClan(long clanId)
    {
        SpecificClan clan = SpecificClanManager.Get(clanId);
        if (clan == null) return;
        PersonalClanIdentity[] people = clan.SnapshotPeople();
        bool anyAlive = false;
        foreach (PersonalClanIdentity person in people)
        {
            if (person == null) continue;
            if (person.is_alive)
            {
                anyAlive = true;
                continue;
            }
            // 首条、末两条之外再留几件大事(见 BiographySystem.Trim)，一生的起落不至于删光
            List<PersonalHistoryRecord> history = person.personal_history;
            int cap = KeepHistoryHead + KeepHistoryTail + KeepHistoryMajor;
            if (history == null || history.Count <= cap) continue;
            _trimmedRecords += BiographySystem.Trim(history, cap, KeepHistoryTail, KeepHistoryMajor);
        }
        double now = World.world.getCurWorldTime();
        if (anyAlive)
        {
            clan.extinct_since = -1d;
            ThinLiving(clan, people);
            return;
        }
        if (clan.extinct_since < 0d || now < clan.extinct_since)
        {
            // 老存档没有绝嗣时间：建族已满两倍年限的，按早已绝嗣处理(以建族时间计)，免得再等三十年
            bool old = clan.established_timestamp >= 0d && now >= clan.established_timestamp &&
                       Date.getYearsSince(clan.established_timestamp) >= ExtinctYears * 2;
            clan.extinct_since = old ? clan.established_timestamp : now;
            if (!old) return;
        }
        // 绝嗣满百年：只留要人(见 ThinCentury)，一个要人都没有的整族销户
        // 先师之后不销户(见 GentrySystem.Sage)
        if (Date.getYearsSince(clan.extinct_since) >= CenturyYears && !IsEmpireClan(clan) && !clan.tenno_house &&
            string.IsNullOrEmpty(clan.sage_school))
        {
            if (!ThinCentury(clan, people)) return;
            clan.dispose();
            PrunedClans.Add(clan.id);
            _prunedPeople += people.Length;
            return;
        }
        if (clan.tenno_house || Date.getYearsSince(clan.extinct_since) < ExtinctYears || people.Length > SmallClanSize) return;
        if (IsHistoricClan(clan, people)) return;
        clan.dispose();
        PrunedClans.Add(clan.id);
        _prunedPeople += people.Length;
    }

    // 现存帝国的皇族
    private static bool IsEmpireClan(SpecificClan clan)
    {
        if (ModClass.EMPIRE_MANAGER == null) return false;
        foreach (EmpireCraft.Scripts.Layer.Empire empire in ModClass.EMPIRE_MANAGER)
            if (empire?.data != null && empire.data.empire_specific_clan == clan.id) return true;
        return false;
    }

    private static bool IsHistoricClan(SpecificClan clan, PersonalClanIdentity[] people)
    {
        if (clan.HasHistoryEmpire() || !string.IsNullOrEmpty(clan.empire_name)) return true;
        // 列过世家豪族的旧族留着：后人还能再起(见 FamilyRoots)
        if (FamilyRoots.Fallen(clan) || GentrySystem.IsLanded(clan)) return true;
        if (ModClass.EMPIRE_MANAGER != null)
            foreach (EmpireCraft.Scripts.Layer.Empire empire in ModClass.EMPIRE_MANAGER)
                if (empire?.data != null && empire.data.empire_specific_clan == clan.id) return true;
        foreach (PersonalClanIdentity person in people)
        {
            if (person == null) continue;
            if (WalletReserveTransfers.HasAssets(person.wallet_reserve)) return true;
            if (HasPeerage(person) || !string.IsNullOrEmpty(person.officeName) ||
                !string.IsNullOrEmpty(person.fullOfficeName) || person.ownedTitleNames?.Count > 0) return true;
            // 是在世者的父母或配偶：删了在世者的族谱就断了
            foreach (long child in person.children ?? new List<long>())
                if (SpecificClanManager.getPerson(child)?.is_alive == true) return true;
            if (person.lover.identity > 0 && SpecificClanManager.getPerson(person.lover.identity)?.is_alive == true) return true;
        }
        return false;
    }

    private static void FinishPrune()
    {
        if (PrunedClans.Count > 0)
            SpecificClanManager.RemoveClans(PrunedClans);
        LogService.LogInfo($"[EmpireCraft][族谱瘦身] 删去绝嗣宗族 {PrunedClans.Count} 个、去世百年只留要人 {_thinnedClans} 族(共删 {_prunedPeople} 人)，" +
                           $"精简死者生平 {_trimmedRecords} 条；现有宗族 {SpecificClanManager._specificClans.Count} 个、" +
                           $"族谱身份 {SpecificClanManager._globalPersonLookup.Count} 人");
        PrunedClans.Clear();
    }

    #endregion

    #region 继承人(无小人模式)

    // 王位空缺、实体族人里找不到继承人时(皇族多半已成了虚拟族人)：按继承顺序——子女 → 孙辈 → 其他族人——
    // 在虚拟族人里挑一位能继承的(优先成年人)，当场落成实体。先君的子女、兄弟，再到整个世系(本宗和分出去的各支，
    // 如受封的诸王一系)里的族人。都没有就是真的绝嗣(不再从百姓里认一位宗室远支，世系图上的人都要真有来历)
    private static readonly ClanRelation[][] HeirPriority =
    {
        new[] { ClanRelation.CHILD },
        new[] { ClanRelation.SSGB, ClanRelation.SSGG }
    };

    public static Actor RealizeHeir(Kingdom kingdom) => FindVirtualHeir(kingdom, null)?.Realize();

    // 同上，只挑族谱上成年的；落成后按 accept 复核，不合格当场并回人口(军阀接班，见 ModernAutonomySystem.CliqueSuccessor)。
    // 以前没有成年的虚拟族人就挑个孩子落成、复核不过又并回，每轮出缺都来一遍
    public static Actor RealizeHeir(Kingdom kingdom, Func<Actor, bool> accept)
    {
        PersonalClanIdentity heir = FindVirtualHeir(kingdom, person => person.age >= KinRoster.AdultAge);
        return heir == null ? null : RealizeFirst(new[] { heir }, accept, 1);
    }

    private static PersonalClanIdentity FindVirtualHeir(Kingdom kingdom, Func<PersonalClanIdentity, bool> filter)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled || kingdom?.data == null || kingdom.isRekt()) return null;
        filter ??= _ => true;
        PersonalClanIdentity last = SpecificClanManager.getPerson(kingdom.GetOrCreate().last_ruler_identity_id);
        SpecificClan clan = (kingdom.IsEmpire() ? kingdom.GetEmpire()?.EmpireSpecificClan : null) ?? last?._specificClan;
        PersonalClanIdentity heir = null;
        // 华夏一系不立女主(见 EmpireCraftKingdomBehCheckHeir.BarredBySex)：宗族不是男子优先的也只挑男子，不然挑出来又被退回、一直空着
        bool maleOnly = EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.MaleOnlyThrone(kingdom);
        if (last != null)
        {
            List<(ClanRelation rel, PersonalClanIdentity id)> relations = SpecificClanManager.FindAllRelations(last);
            foreach (ClanRelation[] group in HeirPriority)
            {
                heir = PickHeir(relations.Where(pair => group.Contains(pair.rel)).Select(pair => pair.id).Where(filter), last, maleOnly);
                if (heir != null) break;
            }
            heir ??= PickHeir(relations.Select(pair => pair.id).Where(filter), last, maleOnly);
        }
        // 整个世系里找：藩王一系优先(见 PrinceLineage)
        if (heir == null && clan != null)
        {
            List<PersonalClanIdentity> lineage = SpecificClanManager.LineageClans(clan).SelectMany(member => member.SnapshotPeople())
                .Where(filter).ToList();
            heir = PickHeir(lineage.Where(PrinceLineage.InLine), null, maleOnly) ?? PickHeir(lineage, null, maleOnly);
        }
        return heir;
    }

    // 宗室旁支入继：从都城人口中认一位宗室远支，编入皇族、改用皇族的姓。
    // 纯净地图下不从人口生成实体：记一位新人入谱编进这一族(RoleRecruit.Cadet)，下游还要实体(立储、即位)，这时从族谱落成，
    // 办完由各自的并回收回人口(2026-12-03 第 7 期收尾)
    public static Actor SpawnCadet(Kingdom kingdom, SpecificClan clan)
    {
        if (kingdom?.capital == null || clan == null) return null;
        if (RoleRecruit.Active) return RoleRecruit.Embody(RoleRecruit.Cadet(kingdom, clan), out _);
        Actor actor = CityPopulationSystem.SpawnOfficial(kingdom.capital, kingdom);
        if (actor == null) return null;
        try
        {
            if (!string.IsNullOrWhiteSpace(clan.name))
            {
                actor.GetModName().familyName = clan.name;
                actor.GetModName().SetName(actor);
            }
            clan.addActor(actor);
            string text = string.Format(LM.Get("virtual_heir_cadet_history"), kingdom.GetKingdomName(), actor.getName());
            Layer.Empire empire = kingdom.IsEmpire() ? kingdom.GetEmpire() : null;
            if (empire != null) EventRecorder.Record(empire, text, actor);
            else EventRecorder.Record(kingdom, text, actor);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][虚拟族谱] 宗室旁支入继失败: {exception.Message}");
        }
        return actor;
    }

    private static PersonalClanIdentity PickHeir(IEnumerable<PersonalClanIdentity> people, PersonalClanIdentity last, bool maleOnly) =>
        people.Where(person => person != null && person.is_alive && person.is_virtual && !RealisticAgeSystem.Overdue(person) &&
                               EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.SexEligible(person, last, maleOnly, false))
            .OrderByDescending(person => person.age >= HeadMinAge)
            .ThenByDescending(person => person.age)
            .FirstOrDefault();

    // 和正在统治的宗族同一世系(分出去的诸王各支)：不销户、添丁不受宗族人数上限，皇统绝嗣时从这些真实支脉里找人
    private static readonly HashSet<long> RulingRoots = new();
    private const int RoyalLineageMinCities = 3;
    private static float _rulingRootsAt = -100f;

    private static bool IsRulingLineage(SpecificClan clan)
    {
        if (clan == null || World.world?.kingdoms == null) return false;
        // 统治宗族的始祖宗族：几秒重算一次(逐个宗族检查时不必每次都扫一遍所有国家)
        if (UnityEngine.Time.realtimeSinceStartup - _rulingRootsAt > 5f)
        {
            _rulingRootsAt = UnityEngine.Time.realtimeSinceStartup;
            RulingRoots.Clear();
            foreach (Kingdom kingdom in World.world.kingdoms)
            {
                if (kingdom?.data == null || kingdom.isRekt()) continue;
                SpecificClan ruling = kingdom.IsEmpire() ? kingdom.GetEmpire()?.EmpireSpecificClan : null;
                ruling ??= KingdomRulers.HouseOf(kingdom);
                if (ruling == null) continue;
                SpecificClan root = ruling.GetRootClan();
                RulingRoots.Add(root.id);
                // 亡国后不销户的只记帝国皇族、据有三城以上王国的王族(用户 2026-12-12 选"要")：
                // 部落、小国的酋长家照旧可以销户，不然几百年下来族谱越积越大(核心实测 223 年记了 884 家)
                if (kingdom.IsEmpire() || (kingdom.cities?.Count ?? 0) >= RoyalLineageMinCities) root.royal_lineage = true;
            }
        }
        return RulingRoots.Contains(clan.GetRootClan().id);
    }

    // 当过统治家族的世系(亡国的帝国皇族、三城以上王国的王族，连同分出去的各支)：不整族销户(见 SpecificClan.royal_lineage)；
    // 旧档没有标记的，统治过帝国的照帝国名认
    private static bool IsFormerRoyal(SpecificClan clan)
    {
        SpecificClan root = clan?.GetRootClan();
        // 建过帝国的：沿分家往上找(称帝的可能是分支，旧档始祖没记 royal_lineage)，同复国认祖上那一家(见 RealmNamingSystem.RestorationHouse)；
        // 本世系正在别处称帝的那里返回空，但正在统治的另有 ruling、IsRulingLineage 管
        return root != null && (root.royal_lineage || RealmNamingSystem.RestorationHouse(clan) != null);
    }

    // 正在统治某个王国或帝国的宗族(永不销户)
    // 各国的执政宗族，一帧只数一遍(见 FrameStamp)：以前每查一个宗族就把全图各国过一遍、各问一回君主的宗族，
    // 三四百国时族长检查一项占主线程 6%
    private static readonly HashSet<SpecificClan> RulingClans = new();
    private static int _rulingClansFrame = -1;
    private static MapBox _rulingClansWorld;

    private static bool IsRulingClan(SpecificClan clan)
    {
        if (clan == null || World.world?.kingdoms == null) return false;
        if (_rulingClansFrame != FrameStamp.Current || !ReferenceEquals(_rulingClansWorld, World.world))
        {
            RulingClans.Clear();
            foreach (Kingdom kingdom in World.world.kingdoms)
            {
                if (kingdom?.data == null || kingdom.isRekt()) continue;
                SpecificClan imperial = kingdom.IsEmpire() ? kingdom.GetEmpire()?.EmpireSpecificClan : null;
                if (imperial != null) RulingClans.Add(imperial);
                // 没有实体的君主的宗族一样算执政宗族(见 KingdomRulers.HouseOf)
                SpecificClan royal = KingdomRulers.HouseOf(kingdom);
                if (royal != null) RulingClans.Add(royal);
            }
            _rulingClansFrame = FrameStamp.Current;
            _rulingClansWorld = World.world;
        }
        bool ruling = RulingClans.Contains(clan);
        if (CacheAudit.Sampled(16)) CacheAudit.Compare("执政宗族", ruling == ScanRulingClan(clan));
        return ruling;
    }

    // 老办法(逐国问一遍)，只在核对时用(见 CacheAudit)
    private static bool ScanRulingClan(SpecificClan clan)
    {
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt()) continue;
            if (kingdom.IsEmpire() && kingdom.GetEmpire()?.EmpireSpecificClan == clan) return true;
            if (KingdomRulers.HouseOf(kingdom) == clan) return true;
        }
        return false;
    }

    #endregion

    #region 族长(无小人模式)

    // 显赫宗族(统治家族，或有族人做官、有爵位封地、是地主、入了党派、有功名、当君主城主)保留一名实体族长：
    // 族长不会被并入虚拟人口；整个宗族都成了虚拟族人时，每年从中挑一位成年人落成实体当族长。
    // 地方豪强(每城族人最多的两个宗族)也保留实体族长；
    // 其余平民宗族不留实体族长：族长和其他平民一样每月并回虚拟人口(每城每月最多并 10 人，几个月就清完)，
    // 宗族照样留在族谱里，族人以后做了官就又成为显赫宗族；整族虚拟、沉寂 DormantYears 年仍无人出仕的平民宗族销户。
    // 族长死于战乱或饥荒的宗族不再补族长；这样的宗族一个实体族人都不剩时销户——剩下的虚拟族人从族谱里注销，
    // 变成所在城的普通百姓(人数不变)，宗族记录留在族谱里
    private static readonly Dictionary<long, long> ClanHeads = new();
    private static readonly EmpireCraft.Scripts.HelperFunc.FrameBudgetQueue<long> HeadQueue =
        new(1.5d, CheckClanHead, "宗族族长检查");
    private const int HeadMinAge = 16;
    private const int DormantYears = 30;
    // 宗族是否显赫(每年检查族长时重算)；没算过的按显赫处理，读档后第一轮检查前不会误并族长
    private static readonly Dictionary<long, bool> Prominent = new();

    // 地方豪强：每座城族人最多的 MagnatesPerCity 个宗族，即使没人做官也保留实体族长
    private const int MagnatesPerCity = 2;
    private static readonly HashSet<long> Magnates = new();
    private static readonly Dictionary<long, List<long>> MagnatesByCity = new();

    // 某城的地方豪强宗族(族人多的在前)
    public static List<SpecificClan> MagnatesOf(City city)
    {
        var list = new List<SpecificClan>();
        if (city?.data == null || !MagnatesByCity.TryGetValue(city.data.id, out List<long> ids)) return list;
        foreach (long id in ids)
        {
            SpecificClan clan = SpecificClanManager.Get(id);
            if (clan != null) list.Add(clan);
        }
        return list;
    }

    private static void ComputeMagnates()
    {
        Magnates.Clear();
        MagnatesByCity.Clear();
        var byCity = new Dictionary<long, List<(long clan, int size)>>();
        foreach (SpecificClan clan in SpecificClanManager._specificClans)
        {
            if (clan == null) continue;
            int size = 0;
            long cityId = clan.ancestral_city_id;
            foreach (PersonalClanIdentity person in clan.SnapshotPeople())
            {
                if (person == null || !person.is_alive) continue;
                size++;
                if (person._actor?.city?.data != null && !person.is_virtual) cityId = person._actor.city.data.id;
            }
            if (size == 0 || cityId < 0) continue;
            if (!byCity.TryGetValue(cityId, out List<(long, int)> list)) byCity[cityId] = list = new List<(long, int)>();
            list.Add((clan.id, size));
        }
        foreach (KeyValuePair<long, List<(long clan, int size)>> pair in byCity)
            foreach ((long clan, int _) in pair.Value.OrderByDescending(entry => entry.size).Take(MagnatesPerCity))
            {
                Magnates.Add(clan);
                if (!MagnatesByCity.TryGetValue(pair.Key, out List<long> ids)) MagnatesByCity[pair.Key] = ids = new List<long>();
                ids.Add(clan);
            }
    }

    public static bool IsMagnate(SpecificClan clan) => clan != null && Magnates.Contains(clan.id);

    public static bool IsProminent(SpecificClan clan) =>
        clan != null && (!Prominent.TryGetValue(clan.id, out bool prominent) || prominent);

    // 族长人选：在世的实体族人里，符合本族继承性别的优先，其次正支，再取年长者
    private static PersonalClanIdentity PickHead(IEnumerable<PersonalClanIdentity> people) =>
        people.OrderByDescending(person => person.IsHeirPriority())
            .ThenByDescending(person => person.is_main)
            .ThenByDescending(person => person.age)
            .FirstOrDefault();

    public static bool IsClanHead(Actor actor)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled) return false;
        PersonalClanIdentity identity = actor?.GetPersonalIdentity();
        SpecificClan clan = identity?._specificClan;
        if (clan == null || !IsProminent(clan)) return false;
        if (ClanHeads.TryGetValue(clan.id, out long headId))
        {
            PersonalClanIdentity head = SpecificClanManager.getPerson(headId);
            if (head != null && head.is_alive && !head.is_virtual && head._actor != null) return headId == identity.id;
        }
        PersonalClanIdentity chosen = PickHead(clan.SnapshotPeople()
            .Where(person => person.is_alive && !person.is_virtual && person._actor != null));
        if (chosen == null) return false;
        ClanHeads[clan.id] = chosen.id;
        return chosen.id == identity.id;
    }

    // 实体族长死于战乱(战死、所在城正在打仗)或饥荒(饿死、所在城缺粮)：记下来，之后不再补族长
    public static void OnActorDied(Actor actor, AttackType type)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled || actor?.data == null || !IsClanHead(actor)) return;
        SpecificClan clan = actor.GetPersonalIdentity()?._specificClan;
        if (clan == null) return;
        City city = actor.city;
        Data.CityPopulationData data = city == null ? null : CityPopulationSystem.Get(city);
        bool calamity = type == AttackType.Weapon || type == AttackType.Starvation ||
                        city != null && CityPopulationSystem.IsAtWar(city) || data != null && data.last_food_shortage > 0f;
        if (calamity) clan.head_lost_to_calamity = true;
        ClanHeads.Remove(clan.id);
    }

    private static void CheckClanHead(long clanId)
    {
        SpecificClan clan = SpecificClanManager.Get(clanId);
        if (clan == null) return;
        PersonalClanIdentity[] people = clan.SnapshotPeople();
        List<PersonalClanIdentity> entities = people
            .Where(person => person.is_alive && !person.is_virtual && person._actor != null && !person._actor.isRekt())
            .ToList();
        bool ruling = IsRulingClan(clan);
        Prominent[clan.id] = ruling || IsMagnate(clan) ||
                             entities.Any(person => CityPopulationSystem.IsCourtFigure(person._actor, includeClanHead: false));
        if (entities.Count > 0)
        {
            clan.head_lost_to_calamity = false;
            clan.virtual_since = -1d;
            return;
        }
        List<PersonalClanIdentity> virtuals = people.Where(person => person.is_alive && person.is_virtual).ToList();
        if (virtuals.Count == 0) return;
        // 统治家族(连同它分出去的诸王各支)永不销户；亡了国的前朝皇族、王族也不销户
        bool rulingLineage = ruling || IsRulingLineage(clan) || IsFormerRoyal(clan);
        if (clan.head_lost_to_calamity && !rulingLineage)
        {
            // 还在任上的不销户(挂名统领、名将名臣、在任官员、储君……见 Serving)；真要销户先把各国各朝记着的人重收一遍
            PersonDeath.RefreshHeld();
            List<PersonalClanIdentity> dispersed = virtuals.Where(person => !Serving(person)).ToList();
            if (dispersed.Count > 0) Disperse(clan, dispersed);
            return;
        }
        // 平民宗族：不落成族长；整族虚拟沉寂太久就销户(族人编入所在城的普通百姓)。地方豪强照常落成族长。
        // 族中有人挂名统着军、或是名将名臣，不算沉寂(兵出身的统领多是一人一家，以前正中销户、按死了算)
        // 世家豪族也不算沉寂(以前没排除：谱上的人一沉寂就全销户，族众还在，每年又补记一位远支入谱、来年再销)
        if (!ruling && !IsMagnate(clan))
        {
            if (rulingLineage) return;
            double now = World.world.getCurWorldTime();
            if (clan.virtual_since < 0d || now < clan.virtual_since || GentrySystem.IsLanded(clan) || virtuals.Any(Serving)) clan.virtual_since = now;
            else if (Date.getYearsSince(clan.virtual_since) >= DormantYears)
            {
                // 真要销户：先把各国各朝记着的人重收一遍(同一帧里刚记上的储君、权臣……也认得)，有人在任上就不算沉寂
                PersonDeath.RefreshHeld();
                if (virtuals.Any(Serving)) clan.virtual_since = now;
                else Disperse(clan, virtuals, dormant: true);
            }
            return;
        }
        // 纯净地图模式(接近零实体)不为族长落成实体，宗族照常作为虚拟族谱存在；否则每年落成、每月又并回人口
        if (PureMapMode.Enabled) return;
        PersonalClanIdentity heir = PickHead(virtuals.Where(person => person.age >= HeadMinAge)) ?? PickHead(virtuals);
        Actor head = heir?.Realize();
        if (head != null) ClanHeads[clan.id] = heir.id;
    }

    // 还在任上的虚拟族人：挂名统着军团、在世的名将名臣、在任官员(纯净地图下的数据官员，PersonRecruit 招来的多是自成一户)、
    // 派系成员、阁员、储君(见 PersonDeath.Serving)
    private static bool Serving(PersonalClanIdentity person) => PersonDeath.Serving(person);

    private static void Disperse(SpecificClan clan, List<PersonalClanIdentity> virtuals, bool dormant = false)
    {
        string text = LM.Get(dormant ? "virtual_person_clan_dormant" : "virtual_person_clan_dispersed");
        foreach (PersonalClanIdentity person in virtuals)
        {
            // Clan deregistration leaves the people in the background population;
            // it does not confiscate their money or trigger an estate inheritance.
            PreserveDispersedWallet(person);
            // 族谱上到此为止：走身故入口记一笔、收尾(还挂着的官位派系谋划……)；不分遗产、不定谥、不入名将青史(见 PersonDeath)
            PersonDeath.Settle(PersonView.Of(person), DeathKind.Dispersed, text);
            VirtualIds.Remove(person.id);
        }
        ClanHeads.Remove(clan.id);
        Prominent.Remove(clan.id);
        LogService.LogInfo(dormant
            ? $"[EmpireCraft][虚拟族谱] 宗族 {clan.name} 沉寂 {DormantYears} 年无人出仕，销户编入民籍({virtuals.Count} 人)"
            : $"[EmpireCraft][虚拟族谱] 宗族 {clan.name} 族长死于战乱饥荒、已无实体族人，销户({virtuals.Count} 人)");
    }

    #endregion

    // 虚拟族人的寿终与添丁见 VirtualGenealogySystem.Year；各等人家怎么添丁见 GenealogyRules.json

    // 过继(世家无男丁可承，见 GentrySystem.TryAdopt)：有支脉、旁系里未成年或年轻的男丁(不是本支的继承人)就把他过继过来，
    // 记为养父之子(义父 father_in_law)；都没有就从族中远房记一位年轻的族子入谱。返回过继来的人
    // invent：没有支脉可过继时补记一位远房族子(世爵承袭不补，另走远支，见 GentrySystem.Peerage)
    public static PersonalClanIdentity AdoptHeir(SpecificClan clan, PersonalClanIdentity adopter, IEnumerable<SpecificClan> kin,
        bool invent = true)
    {
        if (clan == null || adopter == null || World.world == null) return null;
        EnsureIndex();
        PersonalClanIdentity heir = null;
        foreach (SpecificClan branch in kin ?? Enumerable.Empty<SpecificClan>())
        {
            if (branch == null || branch == clan) continue;
            List<PersonalClanIdentity> sons = branch.LivingPeople.Where(person => person.is_virtual && person.isMale() &&
                                                                                 person.age >= 3 && person.age <= 25).ToList();
            // 本支至少留一个男丁
            if (sons.Count < 2) continue;
            heir = sons.OrderBy(person => person.age).First();
            SpecificClanManager.MoveToClan(heir, clan);
            break;
        }
        if (heir == null && !invent) return null;
        if (heir == null)
        {
            double now = World.world.getCurWorldTime();
            int years = UnityEngine.Random.Range(6, 19);
            heir = new PersonalClanIdentity
            {
                id = OverallHelperFunc.IdGenerator.NextId(),
                specific_clan_id = clan.id,
                actor_id = -1L,
                is_alive = true,
                is_virtual = true,
                virtual_since = now,
                virtual_city_id = adopter.virtual_city_id > 0 ? adopter.virtual_city_id : adopter._actor?.city?.data?.id ?? -1L,
                recordedAge = years,
                birthday = Date.getDate(now - years * 60d),
                birth_time = BornAgo(now, years),
                sex = ActorSex.Male,
                species = adopter.species,
                culture = adopter.culture,
                generation = adopter.generation + 1,
                is_main = true
            };
            heir.name = ChildName(clan, heir, adopter);
            clan.Upsert(heir);
            SpecificClanManager._globalPersonLookup[heir.id] = heir;
            // 远房族子也有生父：谱上有年纪合适的就认，没有就补记
            FamilyRoots.Link(clan, heir);
            VirtualIds.Add(heir.id);
        }
        heir.father_in_law = adopter.id;
        return heir;
    }

    // 世家本宗凋尽而族众还在(见 GentrySystem.Revive)：族中远支记一位成年族人入谱为宗子，
    // 照谱上辈分最晚的族人取姓、文化、物种、辈分，住郡望之城。返回入谱的人
    // sex：指定性别(只立男子的国补男嗣)，在起名之前定，名字跟着性别起
    public static PersonalClanIdentity RecordKinsman(SpecificClan clan, City city, ActorSex? sex = null)
    {
        if (clan == null || city?.data == null || World.world == null) return null;
        EnsureIndex();
        PersonalClanIdentity last = clan.SnapshotPeople().Where(person => person != null && person.is_main)
            .OrderByDescending(person => person.generation).FirstOrDefault();
        if (last == null) return null;
        double now = World.world.getCurWorldTime();
        int years = UnityEngine.Random.Range(22, 41);
        var kinsman = new PersonalClanIdentity
        {
            id = OverallHelperFunc.IdGenerator.NextId(),
            specific_clan_id = clan.id,
            actor_id = -1L,
            is_alive = true,
            is_virtual = true,
            virtual_since = now,
            virtual_city_id = city.data.id,
            sex = sex ?? (clan.isMalePriority() ? ActorSex.Male : ActorSex.Female),
            species = last.species,
            culture = last.culture,
            generation = last.generation,
            is_main = true
        };
        // 补进来的人总要有几年好活：天年短的取得年轻些，不补一个当年就寿终、挑人时又不算数的(见 RealisticAgeSystem.Overdue)
        if (RealisticAgeSystem.Enabled) years = Math.Min(years, Math.Max(22, RealisticAgeSystem.NaturalDeathAge(kinsman) - 8));
        double born = BornAgo(now, years, UnityEngine.Random.Range(0, 12) * 5d);
        kinsman.recordedAge = years;
        kinsman.birthday = Date.getDate(born);
        kinsman.birth_time = born;
        kinsman.name = ChildName(clan, kinsman, last);
        clan.Upsert(kinsman);
        SpecificClanManager._globalPersonLookup[kinsman.id] = kinsman;
        FamilyRoots.Link(clan, kinsman);
        VirtualIds.Add(kinsman.id);
        return kinsman;
    }

    // 照给定的年纪、世代记一位没有实体的族人(剧本里的旧族，见 GentrySystem.OpenSage)；name 空着的按本族起名
    public static PersonalClanIdentity RecordPerson(SpecificClan clan, City city, string culture, int years, int generation,
        PersonalClanIdentity father = null, string name = null)
    {
        if (clan == null || city?.data == null || World.world == null) return null;
        EnsureIndex();
        double now = World.world.getCurWorldTime(), born = BornAgo(now, years, UnityEngine.Random.Range(0, 12) * 5d);
        var person = new PersonalClanIdentity
        {
            id = OverallHelperFunc.IdGenerator.NextId(), specific_clan_id = clan.id, actor_id = -1L, is_alive = true, is_virtual = true,
            virtual_since = now, virtual_city_id = city.data.id, sex = ActorSex.Male, species = father?.species ?? city.getSpecies(),
            culture = culture, generation = generation, is_main = true, recordedAge = years, birthday = Date.getDate(born), birth_time = born,
            surname = clan.name
        };
        if (father != null)
        {
            person.father = father.id;
            father.children.Add(person.id);
        }
        if (string.IsNullOrWhiteSpace(name)) person.name = ChildName(clan, person, father ?? person);
        else
        {
            person.given_name = name;
            person.name = OverallHelperFunc.JoinNameParts(clan.name, name);
        }
        clan.Upsert(person);
        SpecificClanManager._globalPersonLookup[person.id] = person;
        FamilyRoots.Link(clan, person);
        VirtualIds.Add(person.id);
        return person;
    }

    // 宗室添丁(无小人、纯净地图模式，见 RoyalHouseSystem)：在位君主、储君的子女直接记入族谱为虚拟子嗣，不生出实体；
    // 继位、分封等需要时再落成(见 RealizeHeir、EmpireCraftKingdomBehCheckHeir)。不受宗族在世人数上限限制
    public static bool AddRoyalChild(Actor royal, Actor consort)
    {
        PersonalClanIdentity parent = royal?.GetPersonalIdentity();
        if (parent == null) return false;
        return AddRoyalChild(parent, consort?.GetPersonalIdentity(), royal.data.sex, royal.city ?? royal.kingdom?.capital,
            royal.asset?.id);
    }

    // 后宫里没有实体的妃嫔所出(妃嫔按族谱生育，不落成，见 RoyalHouseSystem.TendHarem)：生母记族谱身份，余同上
    public static bool AddRoyalChild(Actor royal, PersonalClanIdentity consort)
    {
        PersonalClanIdentity parent = royal?.GetPersonalIdentity();
        if (parent == null) return false;
        return AddRoyalChild(parent, consort, royal.data.sex, royal.city ?? royal.kingdom?.capital, royal.asset?.id);
    }

    // 没有实体的储君(立储不落成，见 RoyalHouseSystem.TendVirtual)添丁：父母都按族谱记，孩子记在 city
    public static bool AddRoyalChild(PersonalClanIdentity royal, PersonalClanIdentity consort, City city) =>
        royal != null && AddRoyalChild(royal, consort, royal.sex, city, null);

    private static bool AddRoyalChild(PersonalClanIdentity parent, PersonalClanIdentity other, ActorSex parentSex, City city,
        string fallbackSpecies)
    {
        SpecificClan clan = parent?._specificClan;
        if (parent == null || clan == null || World.world == null) return false;
        EnsureIndex();
        double now = World.world.getCurWorldTime();
        var child = new PersonalClanIdentity
        {
            id = OverallHelperFunc.IdGenerator.NextId(),
            specific_clan_id = clan.id,
            actor_id = -1L,
            is_alive = true,
            is_virtual = true,
            virtual_since = now,
            virtual_city_id = city?.data?.id ?? -1L,
            recordedAge = 0,
            birthday = Date.getDate(now),
            birth_time = BornAgo(now, 0),
            sex = UnityEngine.Random.value < 0.5f ? ActorSex.Male : ActorSex.Female,
            species = !string.IsNullOrEmpty(parent.species) ? parent.species : fallbackSpecies,
            culture = parent.culture,
            generation = parent.generation + 1,
            is_main = true
        };
        if (parentSex == ActorSex.Female)
        {
            child.mother = parent.id;
            if (other != null) child.father = other.id;
        }
        else
        {
            child.father = parent.id;
            if (other != null) child.mother = other.id;
        }
        // 西方王室不是正室所出的，不在继承次序里(见 WedlockSystem)
        if (WedlockSystem.Illegitimate(parent, other, city))
        {
            child.birth_status = PersonalClanIdentity.NaturalBorn;
            child.disinherited = true;
        }
        child.name = ChildName(clan, child, parent);
        clan.Upsert(child);
        SpecificClanManager._globalPersonLookup[child.id] = child;
        parent.children.Add(child.id);
        if (other != null && other != parent) other.children.Add(child.id);
        VirtualIds.Add(child.id);
        return true;
    }

    // 按族谱成婚(2026-12-01)：双方都没有实体(虚拟储君娶亲、世家女嫁给虚拟储君，见 RoyalHouseSystem、GentrySystem)时
    // 照 PersonalClanIdentity.setLover 的规矩记夫妻——head 为主(娶、招亲；储君一方为主，同在位的君主、储君成婚)，
    // 鳏寡的已故配偶记录换掉，双方生平各记一笔成婚。对方已有在世的配偶、或已是别人的妾的不成。返回成没成
    public static bool Wed(PersonalClanIdentity head, PersonalClanIdentity spouse, bool recordHistory = true)
    {
        if (head == null || spouse == null || head.id == spouse.id || !head.is_alive || !spouse.is_alive ||
            spouse.is_concubine || !head.IsFreeToMarry(spouse.id) || !spouse.IsFreeToMarry(head.id)) return false;
        head.lover = (spouse.specific_clan_id, spouse.id);
        spouse.lover = (head.specific_clan_id, head.id);
        head.is_main = true;
        spouse.is_main = false;
        if (!recordHistory) return true;
        PersonView self = PersonView.Of(head), partner = PersonView.Of(spouse);
        self.Note(string.Format(LM.Get("personal_history_married"), partner.Name), "personal_history_married",
            partner.Body?.id ?? -1L, spouse.id);
        partner.Note(string.Format(LM.Get("personal_history_married"), self.Name), "personal_history_married",
            self.Body?.id ?? -1L, head.id);
        return true;
    }

    // 给没有实体的储君说亲而城里大族没有合适的人(见 RoyalHouseSystem.TendVirtual)：族中记一位适龄的族人入谱，
    // 照谱上辈分最晚的族人取姓、文化、辈分，住 city。返回入谱的人
    public static PersonalClanIdentity RecordSpouse(SpecificClan clan, City city, ActorSex sex, int years, string species)
    {
        if (clan == null || city?.data == null || World.world == null) return null;
        EnsureIndex();
        PersonalClanIdentity last = clan.SnapshotPeople().Where(person => person != null && person.is_main)
            .OrderByDescending(person => person.generation).FirstOrDefault();
        if (last == null) return null;
        double now = World.world.getCurWorldTime();
        double born = BornAgo(now, years, UnityEngine.Random.Range(0, 12) * 5d);
        var person = new PersonalClanIdentity
        {
            id = OverallHelperFunc.IdGenerator.NextId(),
            specific_clan_id = clan.id,
            actor_id = -1L,
            is_alive = true,
            is_virtual = true,
            virtual_since = now,
            virtual_city_id = city.data.id,
            recordedAge = years,
            birthday = Date.getDate(born),
            birth_time = born,
            sex = sex,
            species = !string.IsNullOrEmpty(species) ? species : last.species,
            culture = last.culture,
            generation = last.generation,
            is_main = true
        };
        person.name = ChildName(clan, person, last);
        clan.Upsert(person);
        SpecificClanManager._globalPersonLookup[person.id] = person;
        VirtualIds.Add(person.id);
        return person;
    }

    // 开国之君的家室(无小人、纯净地图模式)：改朝换代的第一位皇帝多半是年过半百的权臣、宿将，族谱里却往往只有他一人
    // (从人口里落成，或宗族刚为他新立)——身后"皇族已无可立之人"，群臣议立外姓，又换一朝(玩家日志里一百七十年换了
    // 三十五次宗族，开国雄主的统一大业也跟着断)。开国时族里没有两个成年男丁的，按他的年纪补记几个已成年的儿子
    // (年长的儿子膝下再补孙辈)，虚拟入谱，继位、分封时再落成
    private const int FounderHeirMinAge = 36;

    public static int EnsureFounderHouse(Actor founder)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled || founder?.data == null || World.world == null) return 0;
        PersonalClanIdentity self = founder.GetPersonalIdentity();
        SpecificClan clan = self?._specificClan;
        int age = founder.getAge();
        if (self == null || clan == null || age < FounderHeirMinAge) return 0;
        EnsureIndex();
        int adults = clan.SnapshotPeople().Count(person => person != self && person.is_alive && person.isMale() && person.age >= 16);
        if (adults >= 2) return 0;
        double now = World.world.getCurWorldTime();
        City city = founder.city ?? founder.kingdom?.capital;
        string species = !string.IsNullOrEmpty(self.species) ? self.species : founder.asset?.id;
        int sons = age >= 50 ? 3 : 2, added = 0;
        int fatherAge = 19 + UnityEngine.Random.Range(0, 8);
        for (int i = 0; i < sons && fatherAge <= age - 16; i++)
        {
            int sonAge = age - fatherAge;
            PersonalClanIdentity son = AddGrownChild(clan, self, sonAge, city, species, now);
            added++;
            int at = 20 + UnityEngine.Random.Range(0, 6);
            for (int j = 0; j < 2 && sonAge >= 38 && at <= sonAge - 16; j++)
            {
                AddGrownChild(clan, son, sonAge - at, city, species, now);
                added++;
                at += 3 + UnityEngine.Random.Range(0, 4);
            }
            fatherAge += 2 + UnityEngine.Random.Range(0, 5);
        }
        if (added > 0) LogService.LogInfo($"[EmpireCraft][开国补嗣] {founder.getName()}({age}岁) 族谱里没有成年男丁，补记子孙 {added} 人");
        return added;
    }

    // 剧本开局的年轻皇帝(用户 2026-11-04 转玩家"一开局皇帝就死了""国号也给换了")：剧本只写了本人的，够不上开国补嗣的年纪
    // (FounderHeirMinAge)，族里只有他一个，身后皇族绝嗣、裂土换姓改国号(日志里遮娄其开局第 3 年、瞿折罗第 8 年)。
    // 族里没有别的男丁的按他的年纪补记一两个未必成年的儿子，虚拟入谱
    public static int EnsureYoungRulerHouse(Actor ruler)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled || ruler?.data == null || World.world == null) return 0;
        PersonalClanIdentity self = ruler.GetPersonalIdentity();
        SpecificClan clan = self?._specificClan;
        int age = ruler.getAge();
        if (self == null || clan == null || age >= FounderHeirMinAge) return 0;
        EnsureIndex();
        if (clan.SnapshotPeople().Any(person => person != self && person.is_alive && person.isMale())) return 0;
        double now = World.world.getCurWorldTime();
        City city = ruler.city ?? ruler.kingdom?.capital;
        string species = !string.IsNullOrEmpty(self.species) ? self.species : ruler.asset?.id;
        int added = 0;
        for (int years = age - 18 - UnityEngine.Random.Range(0, 4); added < 2 && years >= 1; years -= 2 + UnityEngine.Random.Range(0, 4))
        {
            AddGrownChild(clan, self, years, city, species, now);
            added++;
        }
        if (added > 0) LogService.LogInfo($"[EmpireCraft][开国补嗣] {ruler.getName()}({age}岁) 剧本开局族里只有他一人，补记子嗣 {added} 人");
        return added;
    }

    private static PersonalClanIdentity AddGrownChild(SpecificClan clan, PersonalClanIdentity parent, int years, City city,
        string species, double now)
    {
        double born = BornAgo(now, years, UnityEngine.Random.Range(0, 12) * 5d);
        var child = new PersonalClanIdentity
        {
            id = OverallHelperFunc.IdGenerator.NextId(),
            specific_clan_id = clan.id,
            actor_id = -1L,
            is_alive = true,
            is_virtual = true,
            virtual_since = now,
            virtual_city_id = city?.data?.id ?? parent.virtual_city_id,
            recordedAge = years,
            // 一年 60 秒、一月 5 秒；生日落在 years 年前再往前几个月(见上 born)
            birthday = Date.getDate(born),
            birth_time = born,
            sex = ActorSex.Male,
            species = species,
            culture = parent.culture,
            generation = parent.generation + 1,
            is_main = true
        };
        if (parent.isMale()) child.father = parent.id;
        else child.mother = parent.id;
        child.name = ChildName(clan, child, parent);
        clan.Upsert(child);
        SpecificClanManager._globalPersonLookup[child.id] = child;
        parent.children.Add(child.id);
        VirtualIds.Add(child.id);
        return child;
    }

    internal static string ChildName(SpecificClan clan, PersonalClanIdentity child, PersonalClanIdentity parent)
    {
        // 字表偶尔起出空名(世系里只剩一个"曹")：换个种子再起几次
        string given = "";
        for (int attempt = 0; attempt < 5 && string.IsNullOrWhiteSpace(given); attempt++)
        {
            string generated = CultureService.GenerateCulturalName(MetaType.Unit, child.id + attempt, parent.culture, child.sex);
            string[] parts = (generated ?? "").SplitNameParts();
            given = parts.Length > 0 ? parts[parts.Length - 1] : generated ?? "";
        }
        child.given_name = given;
        child.surname = SurnameInheritanceSystem.SurnameOf(parent);
        if (string.IsNullOrWhiteSpace(child.surname)) child.surname = clan.name;
        // 天皇家只称名(见 JapanCourt)
        if (JapanCourt.IsHouse(clan)) return given;
        return string.IsNullOrWhiteSpace(child.surname) ? given
            : OverallHelperFunc.JoinPersonName(parent.culture, child.surname, given);
    }

    private static void Die(PersonalClanIdentity person)
    {
        bool titled = person.ownedTitleNames?.Count > 0 || !string.IsNullOrWhiteSpace(person.officeName);
        float roll = UnityEngine.Random.value;
        float assassination = AssassinationChance * (titled ? 2f : 1f);
        string cause = roll < assassination ? "assassinated" : roll < assassination + IllnessChance ? "illness" : "natural";
        DeathKind kind = cause == "assassinated" ? DeathKind.Killed : cause == "illness" ? DeathKind.Illness : DeathKind.Natural;
        Bury(person, $"virtual_person_death_{cause}", null, kind);
    }

    // 按族谱处死虚拟族人(族诛、遇刺……地图上没有实体，不用落成，见 EmpireLawSystem、PersonalTieSystem)：
    // 死因写进生平，同实体被杀一样补享年(death_custom)；下手的人(监斩的君主、刺客的主使)记在死因记录上，
    // 同实体死于人手(血债宗室按它回查，见 EmpireLawSystem.RoyalBloodDebt)；身后事同寿终(见 PersonDeath)。
    // executed：伏诛(赐死、处决、革命处刑)——名将名臣的名册记"伏诛"；kind：给定死因种类(战场上斩杀的挂名统领记战死)，
    // 不给的伏诛按伏诛、violent 按死于人手、其余按"亡故"
    public static void Kill(PersonalClanIdentity person, string causeText, bool violent = true, PersonView killer = default,
        bool executed = false, DeathKind? kind = null)
    {
        if (person == null || !person.is_alive || !person.is_virtual || World.world == null) return;
        DeathKind how = kind ?? (executed ? DeathKind.Executed : violent ? DeathKind.Killed : DeathKind.Other);
        Bury(person, "death_custom", causeText, how, killer, executed);
    }

    // 族谱身故：身后事都走人物身故入口(生平死因、凶手恩怨律法、遗产、谥号、名将落局、统领、卸任出阁离派、储君、谋划……见 PersonDeath)，
    // 这里只管族谱自己的账：虚拟族人名单、所在城的背景人口里扣掉这一人、整理宗族。
    // key 是写进生平的词条(带享年；有 causeText 的放在享年前)
    private static void Bury(PersonalClanIdentity person, string key, string causeText, DeathKind kind,
        PersonView killer = default, bool executed = false)
    {
        int age = person.age;
        string text = causeText == null ? string.Format(LM.Get(key), age) : string.Format(LM.Get(key), causeText, age);
        // 这个人原本算在所在城的背景人口里
        City city = person.virtual_city_id > 0 ? World.world.cities.get(person.virtual_city_id) : null;
        PersonDeath.Settle(PersonView.Of(person), kind, text, killer, executed);
        VirtualIds.Remove(person.id);
        if (city != null) CityPopulationSystem.RemovePerson(city, person.species, person.culture);
        try
        {
            person._specificClan?.checkDispose();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 虚拟族人身故后整理宗族失败: {exception.Message}");
        }
    }
}
