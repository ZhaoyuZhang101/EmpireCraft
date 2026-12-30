using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using ai.behaviours;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.AI.KingdomAI;

public class EmpireCraftKingdomBehCheckHeir : GameAIKingdomBase
{
    private sealed class ChildRepairState { public float NextScan; }
    private static readonly ConditionalWeakTable<Actor, ChildRepairState> ChildRepairs = new();
    public override Type OriginalBeh => GetType();

    public override BehResult execute(Kingdom kingdom)
    {
        if (kingdom?.data == null || EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(kingdom))
            return BehResult.Continue;
        // 穿越政权不立储：主席由元老院选(见 TransmigrantSystem.TryHandleVacancy)
        if (EmpireCraft.Scripts.GeneralSystems.TransmigrantSystem.IsTransmigrant(kingdom)) return BehResult.Continue;
        // 教宗国、骑士团国的君位靠推举，不立储
        if (!EmpireCraftKingdomBehCheckKing.NeedSuccession(kingdom) || PapacySystem.ElectsRuler(kingdom))
        {
            kingdom.RecoverToDefaultHeir();
            return BehResult.Continue;
        }
        // 几家正争着王位：定局以前不另立储君(见 ThroneWarSystem)
        if (EmpireCraft.Scripts.GeneralSystems.ThroneWarSystem.Of(kingdom)?.stage == EmpireCraft.Scripts.Data.ThroneWarState.Rally) return BehResult.Continue;
        // 空位按人判(君主改纯数据的国 king 留空，君主是国官职的任上者，见 KingdomRulers)
        bool vacancy = !kingdom.HasRulerPerson();
        if (vacancy && kingdom.IsEmpire() && ConstitutionalSuccessionSystem.ThroneBound(kingdom.GetEmpire()))
        {
            ConstitutionalSuccessionSystem.TryHandleVacancy(kingdom);
            return BehResult.Continue;
        }
        // 秘密立储：皇帝在诸皇子里按才具暗定储君(见 LateImperialSystem)
        if (!vacancy) LateImperialSystem.Designate(kingdom);
        // 在位时从本继承法起点复查，不保留以前级联到旁系的结果。
        InstallHeir(kingdom, ResolveHeir(kingdom, vacancy));
        return BehResult.Continue;
    }

    private static void InstallHeir(Kingdom kingdom, (PersonView heir, string relation) result)
    {
        kingdom.RecoverToDefaultHeir();
        PersonView heir = result.heir;
        Actor body = heir.Body;
        // 不立女主的国不立女储君(见 BarredBySex)：各条择立的路都已筛过，这里是最后一道。
        // 没有实体的储君(虚拟族人，立储不落成)按族谱判，即位落成时再照实体复核
        bool fit = body != null
            ? IsFitCandidate(body, null) && !ForeignRuler(kingdom, body) && !BarredBySex(kingdom, body)
            : heir.Virtual && heir.Identity != null && !heir.Identity.disinherited && !(MaleOnlyThrone(kingdom) && !heir.Male) &&
              !RealisticAgeSystem.Overdue(heir.Identity) && !ForeignRuler(kingdom, heir.Identity);
        if (!fit)
        {
            kingdom.RemoveHeir();
            kingdom.StartToChooseHeir();
            return;
        }
        // 先君的亲生子女落在别的宗族(生时随了母亲或父亲那一族)：立为储君就认祖归宗，入先君的宗族、随先君的姓，
        // 帝系、王系不随储君的生母换姓(用户 2026-10-28 问"为什么皇帝会换姓")
        body?.CheckSpecificClan(false);
        PersonalClanIdentity person = body != null ? body.GetPersonalIdentity() : heir.Identity;
        ReturnToLine(PredecessorOf(kingdom), person, body);
        if (body != null) kingdom.SetHeir(body);
        else kingdom.SetHeir(person);
        kingdom.ChooseHeirFinished();
        // 按族谱身份比较：背景人口里的子孙每次复查可能被重新落成新的单位，单位编号会变，人还是那个人
        long identity = person?.id ?? -body.getID() - 2;
        var data = kingdom.GetOrCreate();
        if (data.logged_heir_identity == identity) return;
        data.logged_heir_identity = identity;
        // 秘密立储不昭告天下(见 LateImperialSystem)
        if (LateImperialSystem.SecretSuccession(kingdom)) return;
        TranslateHelper.LogKingChooseHeir(kingdom, result.relation, body != null ? PersonView.Of(body) : heir);
    }

    // 认祖归宗：储君是先君(本宗主位)的亲生子女、却在另一个世系里，挪进先君的宗族、随先君的姓(名字本来不带姓的文化不加姓)。
    // 外家入继的(先君外嫁女儿的后代)、兄弟旁支不是先君亲生的，不挪。没有实体的储君改族谱(MoveToClan、ApplySurname 都认虚拟族人)
    private static void ReturnToLine(PersonalClanIdentity parent, PersonalClanIdentity child, Actor body)
    {
        SpecificClan line = parent?._specificClan;
        if (child == null || line == null || !parent.is_main || parent.is_concubine || child.id == parent.id ||
            child.father != parent.id && child.mother != parent.id && !parent.children.Contains(child.id) ||
            SpecificClanManager.SameLineage(child._specificClan, line)) return;
        SpecificClanManager.MoveToClan(child, line);
        string surname = !string.IsNullOrWhiteSpace(parent.surname) ? parent.surname : SurnameInheritanceSystem.SurnameOf(parent);
        bool hasSurname = body != null ? !string.IsNullOrWhiteSpace(body.GetModName()?.familyName) : !string.IsNullOrWhiteSpace(child.surname);
        if (line.Patrilineal() || line.Matrilineal() || hasSurname)
            SurnameInheritanceSystem.ApplySurname(child, surname);
    }

    // 死亡、退位和真正的王位空缺才允许兄弟→孙辈→宗族→官员的原有兜底。
    // realize：真要即位(王位检查)时挑中的虚拟族人当场落成、照实体复核，不合格的并回人口、照原顺序换下一位(见 ResolveHeir)；
    // 君主刚被移走(身故、废立、兵变、篡位、禅让，见 KingdomPatch.KingLeft、ActorPatch)只排人选不落成——
    // 新君未必是他，落成交给王位检查即位那一刻(EmpireCraftKingdomBehCheckKing.ChooseKingFromHeir → HeirBody)
    public static void PrepareForSuccession(Kingdom kingdom, PersonalClanIdentity predecessor = null, bool realize = true)
    {
        if (kingdom?.data == null || EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(kingdom) ||
            !EmpireCraftKingdomBehCheckKing.NeedSuccession(kingdom)) return;
        InstallHeir(kingdom, ResolveHeir(kingdom, true, predecessor, realize));
    }

    // 储君的实体：在地图上的直接取；没有实体的(虚拟族人，立储不落成)当场落成，落成后照实体复核(同即位)，
    // 不合格的并回人口、储位作废另立，返回空。即位、改立、要储君本人出面又会改变局面的事(就藩、出质、随流亡朝廷……)才用
    public static Actor HeirBody(Kingdom kingdom)
    {
        if (kingdom?.data == null) return null;
        PersonView heir = kingdom.GetHeirPerson();
        if (heir.Body != null) return heir.Body;
        if (!heir.Virtual || heir.Identity == null) return null;
        Actor body = RealizeChecked(kingdom, heir.Identity, PredecessorOf(kingdom));
        if (body != null)
        {
            kingdom.SetHeir(body);
            return body;
        }
        NeoModLoader.services.LogService.LogInfo(
            $"[EmpireCraft][继承] {kingdom.GetKingdomName()} 的储君 {heir.Name} 落成后不合格(或无处落脚)：储位作废，另立");
        // 钦定的名分一并撤掉(不然下一轮又照钦定立回他)；他已记进落成失败名单，冷却期内挑储君跳过(见 RecentlyFailed)
        if (kingdom.IsDesignatedHeir(heir.Identity)) kingdom.ClearDesignatedHeir();
        kingdom.RemoveHeir();
        kingdom.StartToChooseHeir();
        return null;
    }

    // 即位时落成：虚拟族人落成后照实体复核(FitBody)，不合格的当场并回人口(见 KinRoster.RealizeFirst)；
    // 落成不了、复核不过的记下来(见 RecentlyFailed)
    private static Actor RealizeChecked(Kingdom kingdom, PersonalClanIdentity person, PersonalClanIdentity parent)
    {
        if (person == null) return null;
        // 早该寿终的(旧档里先前就立下的储君)不请出来即位
        Actor body = RealisticAgeSystem.Overdue(person) ? null : KinRoster.RealizeFirst(new[] { person }, actor => FitBody(kingdom, actor, parent), 1);
        if (body == null) NoteRealizeFailed(person);
        return body;
    }

    // 落成复核不过的人(多半是族谱记的城没了、找不到落脚处，或落成后不合格)：记下族谱身份与时间，冷却期内挑储君跳过他——
    // 不然撤了储，在位复查按族谱又把他立回来，到要用时再落成失败，来回空转。不存档(换世界清掉；读档后时间对不上的作废)
    private const double RealizeFailYears = 5d;
    private static readonly Dictionary<long, double> RealizeFailed = new();
    private static object _failWorld;

    private static bool RecentlyFailed(long identityId)
    {
        if (!ReferenceEquals(_failWorld, World.world))
        {
            _failWorld = World.world;
            RealizeFailed.Clear();
            return false;
        }
        if (RealizeFailed.Count == 0 || !RealizeFailed.TryGetValue(identityId, out double at)) return false;
        double now = World.world.getCurWorldTime();
        if (now >= at && Date.getYearsSince(at) < RealizeFailYears) return true;
        RealizeFailed.Remove(identityId);
        return false;
    }

    private static void NoteRealizeFailed(PersonalClanIdentity person)
    {
        if (person == null || World.world == null) return;
        RecentlyFailed(person.id);
        RealizeFailed[person.id] = World.world.getCurWorldTime();
    }

    // 落成失败名单里还在冷却的：挑人时一并跳过(藩王直接即位那条也认 skip)
    private static void SkipRecentFailures(HashSet<long> skip)
    {
        if (RealizeFailed.Count == 0) return;
        foreach (long id in RealizeFailed.Keys.ToList())
            if (RecentlyFailed(id)) skip.Add(id);
    }

    // skip 里放这个记号：连着落成不成满额，这一轮只在地图上的人里排
    private const long SkipVirtual = long.MinValue;

    // 储君按规矩即不了位(不立女主的国里储君是女子：旧档留下的、别的途径立的)：储位作废、钦定的名分一并撤掉，
    // 当场照继承顺序另立一位，返回新储君；没有合规的人返回空(储位空着，君位照无人可立处理，见 EmpireCraftKingdomBehCheckKing)。
    // 以前只撤储位不撤钦定：下一轮王位检查又把同一个人立回来，君位一直空着，要把储君赐死才解得开
    public static Actor ReplaceBarredHeir(Kingdom kingdom, Actor barred)
    {
        if (kingdom?.data == null) return null;
        if (barred != null && kingdom.IsDesignatedHeir(barred)) kingdom.ClearDesignatedHeir();
        kingdom.RemoveHeir();
        PrepareForSuccession(kingdom);
        Actor next = kingdom.GetHeir();
        if (next == null || next == barred || BarredBySex(kingdom, next) || ForeignRuler(kingdom, next) ||
            InJail(next.GetPersonalIdentity()))
        {
            kingdom.RemoveHeir();
            kingdom.StartToChooseHeir();
            return null;
        }
        return next;
    }

    public static PersonalClanIdentity PredecessorOf(Kingdom kingdom)
    {
        // 在位的君主：原版 king 实体，或君主改纯数据的国里君主眼下的实体；没有实体的纯数据君主直接取族谱身份
        Actor reigning = kingdom?.king ?? kingdom.RulerBody();
        if (reigning != null)
        {
            reigning.CheckSpecificClan(false);
            PersonalClanIdentity current = reigning.GetPersonalIdentity();
            if (current != null) return current;
        }
        else if (kingdom.RulerPerson().Identity is PersonalClanIdentity seated) return seated;
        return kingdom == null ? null : SpecificClanManager.getPerson(kingdom.GetOrCreate().last_ruler_identity_id);
    }

    // 成年、年幼的界线(继承排序用)
    private const int GrownAge = 16, TenderAge = 6;

    // 不立娃娃、兄终弟及的政体：游牧、阿拉伯、原始部落
    private static bool SeniorFirst(Kingdom kingdom) =>
        kingdom?.GetRegime()?.type is RegimeType.YouMu or RegimeType.NomadFeudalism or RegimeType.Arabic or RegimeType.Origin
            or RegimeType.OriginFeudalism;

    // 交接时落成储君至多试几人：落成后复核不过(多半是没处落脚)的跳过，照原顺序换下一位
    private const int MaxRealizeTries = 6;

    // 挑储君(2026-12-01 立储不落成，即位才落成)。各条继承法照族谱排出人选，不落成：在地图上的照实体判，
    // 虚拟族人按族谱判(见 Accept)。realize(缺省同 allowFallback，即王位空缺、真要即位时)：挑中的虚拟族人当场落成，
    // 落成后照实体复核，不合格的并回人口、照原顺序换下一位；不落成时(在位复查)挑中的虚拟族人直接记为储君
    public static (PersonView heir, string relation) ResolveHeir(Kingdom kingdom, bool allowFallback,
        PersonalClanIdentity predecessor = null, bool? realize = null)
    {
        if (kingdom?.data == null) return (default, "");
        bool bodies = realize ?? allowFallback;
        var skip = new HashSet<long>();
        SkipRecentFailures(skip);
        for (int tries = 0; ; tries++)
        {
            var plan = PlanHeir(kingdom, allowFallback, predecessor, skip, bodies);
            if (!bodies || !plan.heir.Virtual) return plan;
            if (plan.heir.Identity == null || skip.Contains(SkipVirtual)) return (default, "");
            // 连着落成不成满额：跳过虚拟族人再排一轮(只在地图上的人里挑)
            if (tries >= MaxRealizeTries)
            {
                skip.Add(SkipVirtual);
                continue;
            }
            Actor body = RealizeChecked(kingdom, plan.heir.Identity, predecessor ?? PredecessorOf(kingdom));
            if (body != null) return (PersonView.Of(body), plan.relation);
            skip.Add(plan.heir.Identity.id);
        }
    }

    // 照继承顺序排出人选(不落成；skip 里的是交接时落成复核不过的)。bodies：交接时——兜底里本来就落成的几条
    // (群臣议立、万世一系择立)照旧落成；藩王直接即位只排人选，由 ResolveHeir 落成复核
    private static (PersonView heir, string relation) PlanHeir(Kingdom kingdom, bool allowFallback,
        PersonalClanIdentity predecessor, HashSet<long> skip, bool bodies)
    {
        // 剧本点名的继承名单优先：先帝后来添的皇子、强者继承都不顶替
        PersonView scripted = ScriptedHeir(kingdom, skip);
        if (scripted.Alive)
            return (scripted, LM.Get("designated_heir_relation").ColorString(pColor: new Color(0.9f, 0.3f, 0.2f)));
        PersonalClanIdentity parent = predecessor ?? PredecessorOf(kingdom);
        if (parent == null) return (default, "");
        // 真正交接时不能受十秒修复间隔影响而漏掉异地子女、误选旁系。
        if (allowFallback && CityPopulationSystem.AbstractPopulationEnabled) ChildrenOf(parent, true);
        SuccessionLawType law = kingdom.GetSuccessionLaw();
        if (law == SuccessionLawType.强者继承法)
            return CheckStrongestHeir(kingdom, parent, !allowFallback, skip);
        PersonView designated = DesignatedHeir(kingdom, parent, skip);
        if (designated.Alive)
            return (designated, LM.Get("designated_heir_relation").ColorString(pColor: new Color(0.9f, 0.3f, 0.2f)));
        // 西方的轮位、共治、推举各有次序(见 WesternThrones)；排不出人再照继承法
        PersonView customary = Customary(kingdom, parent, skip);
        if (customary.Alive) return (customary, LM.Get("west_heir_custom").ColorString(pColor: new Color(0.6f, 0.45f, 0.1f)));
        EmpireHeirLawType start = KingdomExtension.ResolveHeirLawStart(law);
        // 兄终弟及仍在交接时按兄弟顺序继承，在位时不预立旁系。
        if (!allowFallback && start == EmpireHeirLawType.siblings) return (default, "");
        var result = CheckHeir(kingdom, start, law, parent, skip, bodies);
        // 兄终弟及(同"国赖长君"那份反馈)：游牧、阿拉伯、部落之国不立娃娃——真到交接时该立的子嗣未满 TenderAge 岁，
        // 而先君有成年的兄弟，由兄弟即位。华夏、西方照旧幼主即位加辅政。虚拟族人的岁数看族谱
        if (allowFallback && SeniorFirst(kingdom) && start != EmpireHeirLawType.siblings &&
            result.heir.Alive && result.heir.Age < TenderAge)
        {
            var sibling = CheckHeir(kingdom, EmpireHeirLawType.siblings, law, parent, skip, bodies);
            if (sibling.heir.Alive && sibling.heir.Age >= GrownAge)
            {
                NeoModLoader.services.LogService.LogInfo(
                    $"[EmpireCraft][继承] {kingdom.GetKingdomName()} 子嗣 {result.heir.Name} 年仅 {result.heir.Age} 岁，由先君之弟 {sibling.heir.Name} 即位");
                return sibling;
            }
        }
        if (allowFallback)
        {
            var crowned = CrownedCognate(kingdom, parent, skip);
            if (crowned.heir.Alive) return crowned;
        }
        if (result.heir.Alive || !allowFallback) return result;
        // 宗室里一个可立的人都没有：先从族中远支记一位成年宗亲入谱(用户 2026-12-11 "至少皇室绝嗣是不合理的"——
        // 历代皇帝无子常有，整个皇族绝嗣几乎没有，总能从远支宗室里过继、入继大统)。以前旁支一空就"皇族绝嗣、天下无主"
        // 西方之国(见 WesternRealm.Applies)：子孙、兄弟都没有时，先由外嫁女儿、姐妹一系的近亲入继(四步之内，哈布斯堡式联姻得国)，
        // 入继者本是别国之君的两国共主；没有这样的血亲才从远支入谱。以前远支入谱在前，外家入继几乎从不发生
        // (核心十字军局 94 年远支入谱 53 次、外家入继 0 次；用户 2026-12-13 "还有联姻扩版图呢，哈布斯堡这种")
        if (WesternRealm.Applies(kingdom))
        {
            var brother = start == EmpireHeirLawType.siblings ? result : CheckHeir(kingdom, EmpireHeirLawType.siblings, law, parent, skip, bodies);
            if (brother.heir.Alive) return brother;
            var grandchild = CheckHeir(kingdom, EmpireHeirLawType.grand_child_generation, law, parent, skip, bodies);
            if (grandchild.heir.Alive) return grandchild;
            var cognate = CognaticHeir(kingdom, parent, skip, 4);
            if (cognate.heir.Alive)
            {
                NeoModLoader.services.LogService.LogInfo(
                    $"[EmpireCraft][继承] {kingdom.GetKingdomName()} 本宗无子孙兄弟，外家血亲 {cognate.heir.Name} 入继");
                return cognate;
            }
        }
        EnsureKinsman(kingdom, parent);
        // 帝国皇位：先君的孙辈仍是直系；子孙都没有、生前又未立储的，交群臣议立(见 SuccessionCouncilSystem)
        if (SuccessionCouncilSystem.Applies(kingdom))
        {
            if (start != EmpireHeirLawType.grand_child_generation)
            {
                result = CheckHeir(kingdom, EmpireHeirLawType.grand_child_generation, law, parent, skip, bodies);
                if (result.heir.Alive) return result;
            }
            // 有藩王一系的：最近的藩王直接即位，不交群臣议立(见 PrinceLineage.DirectPrince；虚拟族人由 ResolveHeir 落成复核)
            var prince = PrinceLineage.DirectPrince(kingdom, parent, skip);
            if (prince.person.Alive) return prince;
            var council = SuccessionCouncilSystem.Resolve(kingdom, parent);
            if (council.handled) return (PersonView.Of(council.actor), council.relation);
        }
        foreach (EmpireHeirLawType step in new[] { EmpireHeirLawType.siblings, EmpireHeirLawType.grand_child_generation,
                     EmpireHeirLawType.random, EmpireHeirLawType.officer })
        {
            // 西方封建制(女性可继承)：本宗旁支之前先按血缘远近找外嫁宗亲的后代入继(见 RoyalMarriageSystem)
            if (step == EmpireHeirLawType.random && PersonalUnionService.AllowsFemaleSuccession(kingdom))
            {
                var cognate = CognaticHeir(kingdom, parent, skip);
                if (cognate.heir.Alive) return cognate;
            }
            if (step == start || step == EmpireHeirLawType.officer && kingdom.IsEmpire()) continue;
            result = CheckHeir(kingdom, step, law, parent, skip, bodies);
            if (result.heir.Alive) return result;
        }
        return (default, "");
    }

    private static List<PersonalClanIdentity> ChildrenOf(PersonalClanIdentity parent, bool forceRepair = false)
    {
        var children = new Dictionary<long, PersonalClanIdentity>();
        foreach (var pair in SpecificClanManager.getChildren(parent))
            if (pair.Item2 != null) children[pair.Item2.id] = pair.Item2;
        // 旧档可能有原版亲子关系，却没有完整的模组索引；只补实际在世单位的缺失链接。
        Actor actor = parent?._actor;
        if (actor != null)
        {
            bool virtualPopulation = CityPopulationSystem.AbstractPopulationEnabled;
            IEnumerable<Actor> nativeChildren = virtualPopulation ? actor.getChildren() :
                actor.getChildren(pOnlyCurrentFamily: false);
            int knownLiving = children.Values.Count(person => person._actor != null && !person._actor.isRekt() && person._actor.isAlive());
            if (virtualPopulation && (forceRepair || knownLiving < actor.current_children_count))
            {
                ChildRepairState repair = ChildRepairs.GetValue(actor, _ => new ChildRepairState());
                if (forceRepair || Time.unscaledTime >= repair.NextScan)
                {
                    repair.NextScan = Time.unscaledTime + 10f;
                    nativeChildren = nativeChildren.Concat(actor.getChildren(pOnlyCurrentFamily: false));
                }
            }
            foreach (Actor child in nativeChildren)
            {
                if (child == null || child.isRekt() || !child.isAlive()) continue;
                child.CheckSpecificClan(false);
                PersonalClanIdentity identity = child.GetPersonalIdentity();
                if (identity == null) continue;
                if (!parent.children.Contains(identity.id)) identity.setParent(parent, recordHistory: false);
                foreach (Actor otherParent in child.getParents())
                {
                    if (otherParent == null || otherParent == actor) continue;
                    otherParent.CheckSpecificClan(false);
                    PersonalClanIdentity other = otherParent.GetPersonalIdentity();
                    if (other != null && (other.sex == ActorSex.Male ? identity.father <= 0 : identity.mother <= 0))
                        identity.setParent(other, recordHistory: false);
                }
                children[identity.id] = identity;
            }
        }
        return children.Values.ToList();
    }

    // 在先君的世系里(本宗或分出去的诸王各支)：立储时先于生在别的宗族的子女——那样的子女即位，皇室就换了姓
    private static bool InLine(PersonalClanIdentity person, PersonalClanIdentity parent) =>
        SpecificClanManager.SameLineage(person?._specificClan, parent?._specificClan);

    private static bool IsEligibleRelative(PersonalClanIdentity person, PersonalClanIdentity parent, bool allowFemale,
        bool maleOnly) =>
        person != null && person.id != parent?.id && person.is_alive && !person.is_concubine &&
        person._specificClan != null && SexEligible(person, parent, maleOnly, allowFemale) && !RealisticAgeSystem.Overdue(person);

    // 按性别、主次能不能继位。不立女主的国(maleOnly，见 MaleOnlyThrone)只认男子，不看宗族是男子优先还是女子优先：
    // 宗族的偏好按始祖的文化定，国按本国文化定，两边对不上时(异族宗族入主、母系氏族阶段、旧档里女子优先的宗族)
    // 以前只挑得出女子，挑出来即位时又被退回，君位一直空着。女子优先的宗族里成了婚的男子记作入赘(is_main 为假)，
    // 生在本族的照样算，嫁入、入赘来的外姓人不算。其余的国照宗族的偏好，允许女子继承的再放开女子
    public static bool SexEligible(PersonalClanIdentity person, PersonalClanIdentity parent, bool maleOnly, bool allowFemale)
    {
        if (person == null) return false;
        if (!maleOnly) return person.CanHeir(parent) || allowFemale && person.sex == ActorSex.Female;
        return person.sex == ActorSex.Male && !person.disinherited && person.id != parent?.id &&
               (person.is_main || BornInLine(person));
    }

    // 生在本族：父亲或母亲和本人同一世系
    private static bool BornInLine(PersonalClanIdentity person)
    {
        PersonalClanIdentity father = person.father > 0 ? SpecificClanManager.getPerson(person.father) : null;
        if (father != null && SpecificClanManager.SameLineage(father._specificClan, person._specificClan)) return true;
        PersonalClanIdentity mother = person.mother > 0 ? SpecificClanManager.getPerson(person.mother) : null;
        return mother != null && SpecificClanManager.SameLineage(mother._specificClan, person._specificClan);
    }

    // 钦定的储君：在世、可继位、仍是先君子嗣(新君即位后自然失效)
    // 剧本继承名单里头一位还在本国(帝国连同成员)、还能继位的；死了、被俘、已经即位的划掉。
    // 名单按族谱身份记(2026-12-01 第 6 期，见 KingdomExtension.ScriptedHeirIdentities)：在地图上的照实体判；
    // 没有实体的族谱人按族谱判，不落成(即位时由 ResolveHeir 落成复核)。这一轮落成复核不过的(skip、冷却中)先跳过、不划掉，轮到下一位
    private static PersonView ScriptedHeir(Kingdom kingdom, HashSet<long> skip)
    {
        List<long> heirs = kingdom.ScriptedHeirIdentities();
        if (heirs == null || heirs.Count == 0) return default;
        bool InRealm(Kingdom realm) =>
            realm != null && (realm == kingdom || kingdom.IsEmpire() && realm.GetEmpire() == kingdom.GetEmpire());
        PersonView found = default;
        for (int i = 0; i < heirs.Count; i++)
        {
            PersonalClanIdentity person = SpecificClanManager.getPerson(heirs[i]);
            bool valid;
            if (KinRoster.Virtual(person))
            {
                valid = !person.disinherited && !(MaleOnlyThrone(kingdom) && person.sex != ActorSex.Male) && !RealisticAgeSystem.Overdue(person) &&
                        !ForeignRuler(kingdom, person) && InRealm(KinRoster.KingdomOf(person));
                if (valid && (RecentlyFailed(person.id) || skip != null && (skip.Contains(person.id) || skip.Contains(SkipVirtual))))
                    continue;
                if (valid) found = PersonView.Of(person);
            }
            else
            {
                Actor actor = KinRoster.OnMap(person) ? person._actor : null;
                valid = actor != null && !Reigns(kingdom, actor) && IsFitCandidate(actor, null) && !ForeignRuler(kingdom, actor) &&
                        !BarredBySex(kingdom, actor) && InRealm(actor.kingdom);
                if (valid && skip != null && skip.Contains(person.id)) continue;
                if (valid) found = PersonView.Of(actor);
            }
            if (valid) break;
            heirs.RemoveAt(i--);
        }
        kingdom.SyncScriptedHeirs();
        return found;
    }

    // 钦定的人可以是没有实体的族谱人(秘密立储按才具暗定，见 LateImperialSystem)：按族谱判，不落成
    private static PersonView DesignatedHeir(Kingdom kingdom, PersonalClanIdentity parent, HashSet<long> skip)
    {
        if (!kingdom.HasDesignatedHeir()) return default;
        PersonView person = kingdom.DesignatedHeirPerson();
        Actor actor = person.Body;
        // 并回人口半途中断、单位还在的(族谱记着虚拟、实体没走)：同 Accept 先接回原单位(不新生成)再照实体判，免得误撤钦定
        if (actor == null && person.Identity is { is_alive: true } stray && !KinRoster.Virtual(stray))
        {
            Actor reattached = stray.Realize();
            if (reattached?.data != null && !reattached.isRekt() && reattached.isAlive()) actor = reattached;
        }
        actor?.CheckSpecificClan(false);
        PersonalClanIdentity identity = actor != null ? actor.GetPersonalIdentity() : person.Identity;
        // 不立女主的国钦定不了女储君(旧档里已经钦定的在这里作废，照继承顺序另立)
        bool barred = actor != null ? BarredBySex(kingdom, actor) : person.Virtual && MaleOnlyThrone(kingdom) && !person.Male;
        bool fit = actor != null ? !Reigns(kingdom, actor) && FitBody(kingdom, actor, parent)
            : person.Virtual && FitPerson(kingdom, identity, parent);
        bool valid = identity != null && fit && (ChildrenOf(parent).Any(child => child.id == identity.id) || CollateralStands(kingdom, parent, identity));
        if (!valid) kingdom.ClearDesignatedHeir();
        if (barred)
            NeoModLoader.services.LogService.LogInfo(
                $"[EmpireCraft][继承] {kingdom.GetKingdomName()} 钦定的储君 {person.Name} 是女子，本国不立女主：储位作废，照继承顺序另立");
        // 交接时落成复核不过的、这一轮只在地图上的人里排的：照继承顺序另立
        if (!valid || skip != null && (skip.Contains(identity.id) || actor == null && skip.Contains(SkipVirtual))) return default;
        return actor != null ? PersonView.Of(actor) : person;
    }

    // 册立储君的候选：先君(在位皇帝)在世、可继位的子嗣。不立女主的国只列皇子(见 MaleOnlyThrone)：
    // 以前公主也在列，册立、秘密立储(按才具挑)、手令都能把公主立为储君，君主身故后她即不了位、又一直占着储位
    // 无小人模式下皇子多是虚拟族人：只数地图上的，"两位以上皇子才议立储"几乎永远凑不齐。
    // 这里只列地图上的(要实体的人选：终端立储禅让、选帝)；连虚拟皇子一起列见 HeirCandidatePeople，挑目标列名单见 VirtualHeirCandidates
    public static List<Actor> HeirCandidates(Kingdom kingdom)
    {
        PersonalClanIdentity parent = PredecessorOf(kingdom);
        if (parent == null) return new List<Actor>();
        bool maleOnly = MaleOnlyThrone(kingdom);
        return ChildrenOf(parent).Select(person => person._actor).Where(actor => CandidateFit(kingdom, actor, parent, maleOnly))
            .Distinct().ToList();
    }

    private static bool CandidateFit(Kingdom kingdom, Actor actor, PersonalClanIdentity parent, bool maleOnly) =>
        IsFitCandidate(actor, parent) && !Reigns(kingdom, actor) && !ForeignRuler(kingdom, actor) &&
        !(maleOnly && actor.data.sex != ActorSex.Male);

    // 册立储君的候选连没有实体的皇子一起列(不落成)：地图上的照实体判，虚拟皇子按族谱判。秘密立储按才具挑(见 LateImperialSystem)
    public static List<PersonView> HeirCandidatePeople(Kingdom kingdom)
    {
        var result = new List<PersonView>();
        PersonalClanIdentity parent = PredecessorOf(kingdom);
        if (parent == null) return result;
        bool maleOnly = MaleOnlyThrone(kingdom);
        var seen = new HashSet<long>();
        foreach (PersonalClanIdentity person in ChildrenOf(parent))
        {
            if (!seen.Add(person.id)) continue;
            if (KinRoster.OnMap(person))
            {
                if (CandidateFit(kingdom, person._actor, parent, maleOnly)) result.Add(PersonView.Of(person._actor));
            }
            else if (KinRoster.Virtual(person) && VirtualHeirFit(person, parent, maleOnly) && !ForeignRuler(kingdom, person)) result.Add(PersonView.Of(person));
        }
        return result;
    }

    // 可以册立的人(群友 2026-12-16 "应该可以考虑立储了""没有直系就从诸王选")：有可继位的子嗣只列子嗣；一个都没有的列宗室——
    // 孙辈、兄弟、诸王各支，藩王一系在前(见 CollateralPool)，按亲疏、年长排。手机立储、册立储君的廷议、AI 执政、人物窗口都照这份；
    // 选帝、领兵、分封等只认亲生子嗣的仍用 HeirCandidatePeople
    private const int MaxCollateralHeirs = 12;

    private sealed class CollateralHeirs
    {
        public long Parent;
        public int Month;
        public List<PersonView> People;
    }

    // 宗室要把整个世系扫一遍，一个月算一回
    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<Kingdom, CollateralHeirs> Collaterals = new();

    public static List<PersonView> DesignationPool(Kingdom kingdom)
    {
        List<PersonView> children = HeirCandidatePeople(kingdom);
        PersonalClanIdentity parent = children.Count > 0 ? null : PredecessorOf(kingdom);
        if (parent == null) return children;
        int month = (int)(World.world.getCurWorldTime() / WorldPace.MonthSeconds);
        CollateralHeirs kept = Collaterals.GetOrCreateValue(kingdom);
        if (kept.People == null || kept.Parent != parent.id || kept.Month != month)
        {
            kept.Parent = parent.id;
            kept.Month = month;
            kept.People = CollateralPool(kingdom, parent).OrderBy(item => item.kinship).ThenByDescending(item => item.person.age)
                .ThenBy(item => item.person.id).Select(item => item.person)
                .Where(person => KinRoster.OnMap(person) ? !Reigns(kingdom, person._actor) && FitBody(kingdom, person._actor, parent) : FitPerson(kingdom, person, parent))
                .Take(MaxCollateralHeirs).Select(person => KinRoster.OnMap(person) ? PersonView.Of(person._actor) : PersonView.Of(person)).ToList();
        }
        return kept.People.Where(person => person.Alive).ToList();
    }

    // 钦定的是旁支：先君没有可继位的子嗣、他还在本族世系里就作数；后来有了子嗣，旁支让位
    private static bool CollateralStands(Kingdom kingdom, PersonalClanIdentity parent, PersonalClanIdentity person)
    {
        bool maleOnly = MaleOnlyThrone(kingdom);
        if (ChildrenOf(parent).Any(child => KinRoster.OnMap(child) ? CandidateFit(kingdom, child._actor, parent, maleOnly)
                : KinRoster.Virtual(child) && VirtualHeirFit(child, parent, maleOnly) && !ForeignRuler(kingdom, child))) return false;
        return person._specificClan != null && SpecificClanManager.LineageClans(parent._specificClan).Contains(person._specificClan) ||
               Kinship(person, Ancestors(parent)) < 99;
    }

    // 储君候选里还没落成的虚拟皇子(只列不落成，筛法同 HeirCandidatePeople)：诉求挑目标列名单用，选中了才落成(见 ClaimTargetRules)
    public static List<PersonalClanIdentity> VirtualHeirCandidates(Kingdom kingdom)
    {
        PersonalClanIdentity parent = PredecessorOf(kingdom);
        if (parent == null) return new List<PersonalClanIdentity>();
        bool maleOnly = MaleOnlyThrone(kingdom);
        return ChildrenOf(parent).Where(person => KinRoster.Virtual(person) && VirtualHeirFit(person, parent, maleOnly) &&
                                              !ForeignRuler(kingdom, person)).ToList();
    }

    // 册立储君的候选连虚拟皇子一共几人(不落成)；adultOnly 只数成年的
    public static int HeirCandidateCount(Kingdom kingdom, bool adultOnly = false)
    {
        PersonalClanIdentity parent = PredecessorOf(kingdom);
        if (parent == null) return 0;
        bool maleOnly = MaleOnlyThrone(kingdom);
        return ChildrenOf(parent).Count(person => KinRoster.Counts(person,
            virtualPerson => VirtualHeirFit(virtualPerson, parent, maleOnly) && !ForeignRuler(kingdom, virtualPerson) &&
                             (!adultOnly || KinRoster.Adult(virtualPerson)),
            actor => IsFitCandidate(actor, parent) && !Reigns(kingdom, actor) && !ForeignRuler(kingdom, actor) &&
                     !(maleOnly && actor.data.sex != ActorSex.Male) && (!adultOnly || actor.isAdult())));
    }

    // 虚拟皇子按族谱能不能列为储君候选(同 IsFitCandidate：没被废储；不立女主的国只列皇子)
    private static bool VirtualHeirFit(PersonalClanIdentity person, PersonalClanIdentity parent, bool maleOnly) =>
        person != null && person.is_alive && person.id != parent?.id && !person.disinherited &&
        !(maleOnly && person.sex != ActorSex.Male) && !RealisticAgeSystem.Overdue(person);

    // 宗人府废了储的(见 EmpireLawSystem.ApplyRoyalCourt)不再入继承人之列
    private static bool IsFitCandidate(Actor actor, PersonalClanIdentity parent) =>
        actor != null && actor != parent?._actor && !actor.isRekt() && actor.isAlive() && actor.isUnitFitToRule() &&
        actor.GetPersonalIdentity()?.disinherited != true;

    // 已经是别国君主的人不按继承法入继(用户 2026-10-16："明明南北朝了，两边的皇帝有时候还会通过继承法同时继承给一个人，
    // 这是华夏又不是西方")：
    //   · 华夏：本帝国以外的君主一概不入继(本帝国的藩王入继大统照旧)；
    //   · 任何文化：别的帝国的皇帝不入继——两朝、两个帝国不因继承法合到一人身上。
    // 一朝绝嗣、群臣迎立另一朝皇帝兼承大统另走廷议(见 SuccessionCouncilSystem、EmpirePartitionSystem.Reunite)；
    // 西方封建、古典共和王国之间的共主联盟不受此限(见 PersonalUnionService)
    public static bool ForeignRuler(Kingdom kingdom, Actor actor)
    {
        if (kingdom == null || actor?.data == null) return false;
        // 他君临的国：原版 king 看所在国；君主改纯数据的国里君主的实体 isKing 是假，按君位认(见 KingdomRulers.RealmOf)
        return ForeignRealm(kingdom, actor.isKing() ? actor.kingdom : KingdomRulers.Active ? KingdomRulers.RealmOf(actor) : null);
    }

    // 没有实体的族谱人：君主改纯数据以后虚拟族人也可能正当着别国的君主，同样不按继承法入继
    public static bool ForeignRuler(Kingdom kingdom, PersonalClanIdentity person)
    {
        if (kingdom == null || person == null || !KingdomRulers.Active) return false;
        return ForeignRealm(kingdom, KingdomRulers.RealmOf(PersonView.Of(person)));
    }

    // 这人正当着别的帝国的皇帝(外家入继、旁支入继不取)
    private static bool ReignsAsEmperor(PersonalClanIdentity person)
    {
        if (person == null) return false;
        if (person._actor?.IsEmperor() == true) return true;
        if (!KingdomRulers.Active) return false;
        Kingdom realm = KingdomRulers.RealmOf(PersonView.Of(person));
        return realm != null && realm.IsEmpire() && realm.GetEmpire()?.CoreKingdom == realm;
    }

    // 这人是不是本国在位的君主(储君不立在位的本人)：原版 king 实体，或君主改纯数据的国里君主为办事落成的实体
    private static bool Reigns(Kingdom kingdom, Actor actor) =>
        actor == kingdom.king || KingdomRulers.DataMode(kingdom) && KingdomRulers.IsRulerOf(PersonView.Of(actor), kingdom);

    private static bool ForeignRealm(Kingdom kingdom, Kingdom realm)
    {
        if (realm == null || realm == kingdom) return false;
        Empire empire = kingdom.GetEmpire();
        // 分封制按宗法各传各的：已在别国为君的一概不入继——天子不承袭封国，诸侯不入继大统，诸侯之间也不兼领(见 ZhouSuccession)
        if (ZhouSuccession.Applies(kingdom)) return true;
        // 本帝国在位的皇帝不下来承袭封国(律令制)：这一制入继的人把原来的国留给子女(见 ChooseKingFromHeir)，
        // 封国立了皇帝，就成了皇帝退位去做藩王、帝位传给皇子，朝廷再兴兵讨自己原来的皇帝(群友 2026-12-12 "宗族国立天子为君")。
        // 封国另从宗室里择人
        if (empire != null && !kingdom.IsEmpire() && realm.IsEmpire() && empire.CoreKingdom == realm &&
            realm.GetRegime() is { type: RegimeType.LvLing }) return true;
        if (empire != null && realm.GetEmpire() == empire) return false;
        if (realm.IsEmpire() && kingdom.IsEmpire()) return true;
        // 西方共主因继承再分：文化不同的小邦每逢共主更替有三分之一不奉新君(见 WesternRealm.UnionRejects)
        if (WesternRealm.UnionRejects(kingdom, realm)) return true;
        try
        {
            return InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(kingdom)) == "Huaxia";
        }
        catch
        {
            return false;
        }
    }

    // 华夏一系不立女主(用户 2026-10-14："不会存在女帝，尤其是华夏，至少继承法不会支持")：宗室继承本就只传男，
    // 群臣劝进的权臣重臣、从都城人口里落成的人、已定下的继承人也照此。以前皇族无人可继时劝进的重臣是女子，
    // 女帝与皇夫所生的子女读档时被挪进皇夫一族，帝系就改了姓(聂高日之后成了崔氏)
    public static bool MaleOnlyThrone(Kingdom kingdom)
    {
        if (kingdom?.data == null) return false;
        try
        {
            return InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(kingdom)) == "Huaxia";
        }
        catch
        {
            return false;
        }
    }

    public static bool BarredBySex(Kingdom kingdom, Actor actor) =>
        actor?.data != null && actor.data.sex != ActorSex.Male && MaleOnlyThrone(kingdom);

    private static bool ThroneBoundRealm(Kingdom kingdom) =>
        kingdom.IsEmpire() && ConstitutionalSuccessionSystem.ThroneBound(kingdom.GetEmpire());

    // 在押的人不立：君位不收在押的人(见 OfficeObject.Accepts)，以前照样把他排成储君，先君一去他即不了位、储君又不换，
    // 君位一直空着(核心实测战国剧本一局 27 回"君主之位不收"，全是储君在押，2026-12-13)。刑满出狱后照常可立
    public static bool InJail(PersonalClanIdentity person) =>
        EmpireCraft.Scripts.GeneralSystems.EmpireLaw.EmpireLawSystem.IsImprisoned(person);

    // 有实体的人能不能立(同以前 Pick 的判法)：能执政、没被废储、不是按规矩不该入继的别国君主、不立女主的国是男子、
    // 万世一系的在皇室世系里。族谱记的性别和落成的人对不上时以人为准(即位时看的是人，见 BarredBySex)
    private static bool FitBody(Kingdom kingdom, Actor actor, PersonalClanIdentity parent) =>
        IsFitCandidate(actor, parent) && !ForeignRuler(kingdom, actor) && !BarredBySex(kingdom, actor) &&
        !InJail(actor.GetPersonalIdentity()) &&
        !ZhouSuccession.OutsideHouse(kingdom, actor.GetPersonalIdentity(), parent) &&
        (!ThroneBoundRealm(kingdom) || ConstitutionalSuccessionSystem.CanInherit(kingdom.GetEmpire(), actor));

    // 没有实体的族谱人(虚拟族人)按族谱能不能立：族谱在世、不是先君、没被废储；不立女主的国只立男子(族谱记的性别)；
    // 万世一系的在皇室世系里、不是妾；不是按规矩不该入继的别国君主(君主改纯数据以后虚拟族人也当君主，见 ForeignRuler)。
    // 原版的能不能执政按族谱判不了，即位落成时照实体复核
    // 落成复核不过、还在冷却的不立(见 RecentlyFailed)
    private static bool FitPerson(Kingdom kingdom, PersonalClanIdentity person, PersonalClanIdentity parent) =>
        KinRoster.Virtual(person) && person.id != parent?.id && !person.disinherited && !RecentlyFailed(person.id) &&
        !(MaleOnlyThrone(kingdom) && person.sex != ActorSex.Male) && !ForeignRuler(kingdom, person) &&
        !InJail(person) && !RealisticAgeSystem.Overdue(person) &&
        !ZhouSuccession.OutsideHouse(kingdom, person, parent) &&
        (!ThroneBoundRealm(kingdom) || ConstitutionalSuccessionSystem.CanInherit(kingdom.GetEmpire(), person));

    // 候选能不能立：在地图上的照实体判；虚拟族人按族谱判，不落成(立储不落成，即位才落成，见 ResolveHeir)；
    // skip 里的是交接时落成复核不过的
    private static PersonView Accept(Kingdom kingdom, PersonalClanIdentity person, PersonalClanIdentity parent, HashSet<long> skip)
    {
        if (person == null || !person.is_alive || skip != null && skip.Contains(person.id)) return default;
        if (KinRoster.Virtual(person))
            return skip?.Contains(SkipVirtual) != true && FitPerson(kingdom, person, parent) ? PersonView.Of(person) : default;
        // 在地图上的(或并回人口半途中断、单位还在的)直接取单位，不新生成
        Actor actor = person.Realize();
        return FitBody(kingdom, actor, parent) ? PersonView.Of(actor) : default;
    }

    // 照顺序挑第一个能立的(不落成)
    private static PersonView Pick(Kingdom kingdom, IEnumerable<PersonalClanIdentity> candidates, PersonalClanIdentity parent,
        HashSet<long> skip, out PersonalClanIdentity selected)
    {
        foreach (PersonalClanIdentity person in candidates)
        {
            PersonView view = Accept(kingdom, person, parent, skip);
            if (!view.Alive) continue;
            selected = person;
            return view;
        }
        selected = null;
        return default;
    }

    private static (PersonView heir, string relation) CheckHeir(Kingdom kingdom, EmpireHeirLawType selection,
        SuccessionLawType law, PersonalClanIdentity parent, HashSet<long> skip, bool bodies)
    {
        // 不立女主的国只在男子里排(见 SexEligible)，政体许不许女子继承、宗族偏好哪一边都不看
        bool maleOnly = MaleOnlyThrone(kingdom);
        bool allowFemale = !maleOnly && PersonalUnionService.AllowsFemaleSuccession(kingdom);
        bool Preferred(PersonalClanIdentity person) =>
            maleOnly ? person.sex == ActorSex.Male : person._specificClan != null && person.IsHeirPriority();
        string relation = LM.Get(selection.ToString());
        IEnumerable<PersonalClanIdentity> candidates;
        switch (selection)
        {
            case EmpireHeirLawType.eldest_child:
            case EmpireHeirLawType.smallest_child:
                // 嫡长子继承：嫡长子早逝而身后有子，嫡长孙承重，先于诸叔
                if (selection == EmpireHeirLawType.eldest_child && law == SuccessionLawType.嫡长子继承法)
                {
                    PersonalClanIdentity first = ChildrenOf(parent).Where(person => Preferred(person) && !person.is_concubine)
                        .OrderByDescending(person => InLine(person, parent)).ThenBy(person => person.birth_status)
                        .ThenByDescending(person => IsBornOfPrimarySpouse(parent, person)).ThenBy(BirthKey).FirstOrDefault();
                    // 早该寿终、族谱还没结到的嫡长子同已故
                    if (first != null && (!first.is_alive || RealisticAgeSystem.Overdue(first)))
                    {
                        var grandsons = ChildrenOf(first).Where(person => IsEligibleRelative(person, first, allowFemale, maleOnly))
                            .OrderByDescending(Preferred)
                            .ThenByDescending(person => IsBornOfPrimarySpouse(first, person)).ThenBy(BirthKey);
                        PersonView grandson = Pick(kingdom, grandsons, parent, skip, out _);
                        if (grandson.Alive)
                            return (grandson, LM.Get("heir_relation_eldest_grandson").ColorString(pColor: new Color(0.9f, 0.3f, 0.2f)));
                    }
                }
                var children = ChildrenOf(parent).Where(person => IsEligibleRelative(person, parent, allowFemale, maleOnly)).ToList();
                // 国赖长君(群友 2026-11-22 "目前有君主绝嗣和君主超低龄化的问题")：先君有成年的儿子时，未满 TenderAge 岁的排到后面——
                // 以前嫡出排在年龄前面，三岁的嫡子压过二十五岁的庶长子；幼子继承更是永远挑最小的那个，襁褓里的也照立。
                // 诸子都没成年的照旧按嫡庶长幼(幼主即位，辅政、太后照常，见 RealisticAgeSystem.IsMinor)
                bool hasAdult = children.Any(person => person.age >= GrownAge);
                // 嫡子优先，嫡系没有合适儿子时仍在自己的子嗣中接续，不提前跳到叔伯。
                // 本宗世系里的子女先于生在别的宗族的(见 InLine)
                // 准正的排在嫡出之后(见 WedlockSystem)
                var ordered = children.OrderByDescending(person => InLine(person, parent))
                    .ThenBy(person => person.birth_status == PersonalClanIdentity.Legitimated).ThenByDescending(Preferred)
                    .ThenByDescending(person => !hasAdult || person.age >= TenderAge)
                    .ThenByDescending(person => law == SuccessionLawType.嫡长子继承法 && IsBornOfPrimarySpouse(parent, person));
                // 幼子继承：成年的儿子里挑最小的，都没成年才挑最小的
                candidates = selection == EmpireHeirLawType.smallest_child
                    ? ordered.ThenByDescending(person => person.age >= GrownAge).ThenBy(person => person.age)
                        .ThenByDescending(person => person.rank).ThenBy(person => person.id)
                    : ordered.ThenByDescending(person => person.age).ThenBy(person => person.rank).ThenBy(person => person.id);
                PersonView child = Pick(kingdom, candidates, parent, skip, out PersonalClanIdentity selected);
                if (child.Alive)
                    relation =string.Format(LM.Get($"rank_child_{(kingdom.IsEmpire() ? "empire" : "kingdom")}_{(selected.sex == ActorSex.Female ? "female" : "male")}"), selected.rank);
                return (child, relation.ColorString(pColor: new Color(0.9f, 0.3f, 0.2f)));
            case EmpireHeirLawType.siblings:
                candidates = SpecificClanManager.GetSiblingsWithRelation(parent).Select(pair => pair.Item2)
                    .Where(person => IsEligibleRelative(person, parent, allowFemale, maleOnly))
                    .OrderByDescending(Preferred).ThenByDescending(person => person.age).ThenBy(person => person.id);
                break;
            case EmpireHeirLawType.grand_child_generation:
                candidates = SpecificClanManager.GetGrandChildren(parent).Select(pair => pair.Item2)
                    .Where(person => IsEligibleRelative(person, parent, allowFemale, maleOnly))
                    .OrderByDescending(Preferred).ThenByDescending(person => person.age).ThenBy(person => person.id);
                break;
            case EmpireHeirLawType.random:
                // 万世一系择立(只在交接的兜底里走到)：照旧在那边挑人落成
                if (kingdom.IsEmpire() && ConstitutionalSuccessionSystem.ThroneBound(kingdom.GetEmpire()))
                    return (bodies ? PersonView.Of(ConstitutionalSuccessionSystem.SelectRoyalHeir(kingdom.GetEmpire())) : default,
                        ConstitutionalSuccessionSystem.SelectionRelation(kingdom.GetEmpire()));
                // 绝嗣：从宗室里按亲疏找人入继(隔几代找到共同的祖先)，同样亲疏的先立成年的、三十岁上下的
                // (帝国皇位另由群臣议立，见 SuccessionCouncilSystem)
                // 整个世系：本宗和分出去的各支(受封诸王一系)
                candidates = SpecificClanManager.LineageClans(parent._specificClan).SelectMany(clan => clan.SnapshotPeople());
                Dictionary<long, int> ancestors = Ancestors(parent);
                candidates = candidates.Where(person => IsEligibleRelative(person, parent, allowFemale, maleOnly))
                    .OrderBy(person => Kinship(person, ancestors)).ThenByDescending(person => person.age >= 18)
                    .ThenBy(person => Math.Abs(person.age - 30)).ThenBy(person => person.id);
                relation = LM.Get("heir_relation_collateral");
                break;
            case EmpireHeirLawType.officer:
                if (kingdom.IsEmpire()) return (default, relation);
                // 城主按人认(纯净地图下多是纯数据人，见 CityLeaders)：有实体的照旧按实体判；没有实体的按族谱判(同虚拟皇子)，
                // 立储不落成，即位那一刻才落成复核(见 HeirBody)
                foreach (City city in kingdom.cities)
                {
                    PersonView leader = city.LeaderPerson();
                    if (!leader.Alive) continue;
                    Actor body = leader.Body;
                    if (body != null ? IsFitCandidate(body, parent) && !(maleOnly && body.data.sex != ActorSex.Male)
                            : leader.Identity != null && skip?.Contains(leader.Identity.id) != true &&
                              skip?.Contains(SkipVirtual) != true && FitPerson(kingdom, leader.Identity, parent))
                        return (leader, relation);
                }
                return (default, relation);
            default: return (default, relation);
        }
        return (Pick(kingdom, candidates, parent, skip, out _), relation.ColorString(pColor: new Color(0.3f, 0.3f, 0.9f)));
    }

    // 只认血亲：遗孀和她娘家是姻亲，不经子女绕过去(见 Cognates 的 bloodOnly)
    // 外家入继：沿父母、子女找先君六步以内的血亲(含外嫁女子的后代)，近的在前；入继者本是别国君主的两国共主。
    // 虚拟族人只看前六个(以前是至多落成六个)，按族谱判、不落成
    private static (PersonView heir, string relation) CognaticHeir(Kingdom kingdom, PersonalClanIdentity parent, HashSet<long> skip, int steps = 6)
    {
        int counted = 0;
        foreach ((PersonalClanIdentity person, int _) in RoyalMarriageSystem.Cognates(parent, steps, true))
        {
            if (person.is_virtual && counted >= 6) continue;
            if (person.is_virtual) counted++;
            PersonView view = Accept(kingdom, person, parent, skip);
            if (!view.Alive || ReignsAsEmperor(person)) continue;
            return (view, LM.Get("heir_relation_cognatic").ColorString(pColor: new Color(0.3f, 0.6f, 0.9f)));
        }
        return (default, "");
    }

    // 西方之国的先君没有在世子女：外孙、外甥一类的外家近亲已是别国君主或储君的，有一定机会排到兄弟、孙辈前面，两国由此同奉一君
    // (用户 2026-12-27"联姻之后好像很少有同时继承几个国家的君主"；机会按国与先君定死，见 WesternRules.CognateFirst)
    private static (PersonView heir, string relation) CrownedCognate(Kingdom kingdom, PersonalClanIdentity parent, HashSet<long> skip,
        bool looking = false)
    {
        WesternRules rules = WesternRules.Config;
        if (kingdom.IsEmpire() || !WesternRealm.Applies(kingdom) || !PersonalUnionService.IsUnionRegime(kingdom) ||
            !looking && ChildrenOf(parent).Any(child => child.is_alive && !child.disinherited) || !rules.CognateFirst(kingdom.id, parent.id)) return (default, "");
        HashSet<long> heirs = null;
        foreach ((PersonalClanIdentity person, int _) in RoyalMarriageSystem.Cognates(parent, rules.cognate_steps, true))
        {
            if (SpecificClanManager.SameLineage(person._specificClan, parent._specificClan)) continue;
            Kingdom home = KingdomRulers.RealmOf(PersonView.Of(person));
            if (home == null)
            {
                heirs ??= new HashSet<long>(World.world.kingdoms.list.Where(realm => realm?.data != null && !realm.isRekt() && realm != kingdom && !realm.IsEmpire())
                    .Select(realm => realm.GetHeirPerson().Identity?.id ?? -1L));
                if (!heirs.Contains(person.id)) continue;
            }
            else if (home == kingdom || PersonalUnionService.IsAtFeudalRealmLimit(PersonView.Of(person))) continue;
            PersonView view = Accept(kingdom, person, parent, skip);
            if (!view.Alive || ReignsAsEmperor(person)) continue;
            if (!looking) NeoModLoader.services.LogService.LogInfo(
                $"[EmpireCraft][继承] {kingdom.GetKingdomName()} 先君无子女，外家 {person.name}({(home != null ? home.GetKingdomName() + "之君" : "别国储君")})先于旁支入继");
            return (view, LM.Get("heir_relation_cognatic").ColorString(pColor: new Color(0.3f, 0.6f, 0.9f)));
        }
        return (default, "");
    }

    private static PersonView Customary(Kingdom kingdom, PersonalClanIdentity parent, HashSet<long> skip)
    {
        foreach (PersonalClanIdentity person in WesternThrones.Order(kingdom, parent, () => ChildrenOf(parent), () => CollateralPool(kingdom, parent)))
        {
            PersonView view = Accept(kingdom, person, parent, skip);
            if (view.Alive) return view;
        }
        return default;
    }

    // 继位次序(只看：不落成、不添人、不写日志；王位页、人物的继承权页用，见 HeirLine)：
    // 前面的人都不在了轮到谁，照交接时的顺序(见 PlanHeir)一路排下去，至多 limit 人。first：已经定下的头一位(分国时各国各有其人)
    public static List<PersonView> LineOf(Kingdom kingdom, int limit, PersonalClanIdentity first = null)
    {
        var line = new List<PersonView>();
        PersonalClanIdentity parent = kingdom?.data == null ? null : PredecessorOf(kingdom);
        if (parent == null || limit <= 0) return line;
        var skip = new HashSet<long>();
        SkipRecentFailures(skip);
        bool Add(PersonView person)
        {
            PersonalClanIdentity identity = person.Identity ?? person.Body?.GetPersonalIdentity();
            if (!person.Alive || identity == null || line.Count >= limit || !skip.Add(identity.id)) return false;
            line.Add(person);
            return true;
        }
        void Drain(Func<(PersonView heir, string relation)> next)
        {
            while (line.Count < limit && Add(next().heir)) { }
        }
        if (first != null) Add(PersonView.Of(first));
        // 秘密立储不点破；此外已经立下的储君排头一位(钦定、剧本点名的都在这里)
        else if (!LateImperialSystem.SecretSuccession(kingdom)) Add(kingdom.GetHeirPerson());
        SuccessionLawType law = kingdom.GetSuccessionLaw();
        if (law == SuccessionLawType.强者继承法)
        {
            Drain(() => CheckStrongestHeir(kingdom, parent, false, skip));
            return line;
        }
        Drain(() => (Customary(kingdom, parent, skip), ""));
        void Step(EmpireHeirLawType step) => Drain(() => CheckHeir(kingdom, step, law, parent, skip, false));
        EmpireHeirLawType start = KingdomExtension.ResolveHeirLawStart(law);
        Step(start);
        if (law == SuccessionLawType.嫡长子继承法) EldestGrandsons(kingdom, parent, line, skip, limit);
        bool west = WesternRealm.Applies(kingdom), empire = SuccessionCouncilSystem.Applies(kingdom);
        if (west) Drain(() => CrownedCognate(kingdom, parent, skip, true));
        if (start != EmpireHeirLawType.siblings && (west || !empire)) Step(EmpireHeirLawType.siblings);
        if (start != EmpireHeirLawType.grand_child_generation) Step(EmpireHeirLawType.grand_child_generation);
        if (west && !empire) Drain(() => CognaticHeir(kingdom, parent, skip, 4));
        if (!empire && PersonalUnionService.AllowsFemaleSuccession(kingdom)) Drain(() => CognaticHeir(kingdom, parent, skip));
        if (line.Count >= limit) return line;
        foreach (PersonalClanIdentity person in CollateralPool(kingdom, parent).OrderBy(item => item.kinship).ThenByDescending(item => item.person.age >= 18)
                     .ThenByDescending(item => item.person.age).ThenBy(item => item.person.id).Select(item => item.person))
        {
            if (line.Count >= limit) break;
            Add(Accept(kingdom, person, parent, skip));
        }
        return line;
    }

    // 嫡长子在世时他的儿子紧跟在他后面：他先走一步，嫡长孙承重，先于诸叔(见 CheckHeir)
    private static void EldestGrandsons(Kingdom kingdom, PersonalClanIdentity parent, List<PersonView> line, HashSet<long> skip, int limit)
    {
        bool maleOnly = MaleOnlyThrone(kingdom), allowFemale = !maleOnly && PersonalUnionService.AllowsFemaleSuccession(kingdom);
        bool Preferred(PersonalClanIdentity person) => maleOnly ? person.sex == ActorSex.Male : person._specificClan != null && person.IsHeirPriority();
        PersonalClanIdentity eldest = ChildrenOf(parent).Where(person => Preferred(person) && !person.is_concubine)
            .OrderByDescending(person => InLine(person, parent)).ThenByDescending(person => IsBornOfPrimarySpouse(parent, person)).ThenBy(BirthKey).FirstOrDefault();
        int at = eldest == null ? -1 : line.FindIndex(person => (person.Identity ?? person.Body?.GetPersonalIdentity())?.id == eldest.id);
        if (at < 0) return;
        foreach (PersonalClanIdentity person in ChildrenOf(eldest).Where(person => IsEligibleRelative(person, eldest, allowFemale, maleOnly))
                     .OrderByDescending(Preferred).ThenByDescending(person => IsBornOfPrimarySpouse(eldest, person)).ThenBy(BirthKey).ToList())
        {
            PersonView view = Accept(kingdom, person, parent, skip);
            if (!view.Alive || !skip.Add(person.id)) continue;
            line.Insert(++at, view);
        }
        if (line.Count > limit) line.RemoveRange(limit, line.Count - limit);
    }

    // 近亲为什么不在次序里(文案键的后半截)；说不出缘由的写不合格
    public static string BarredWhy(Kingdom kingdom, PersonalClanIdentity person)
    {
        if (person.Natural) return "natural";
        if (person.disinherited) return "deposed";
        if (InJail(person)) return "jailed";
        if (person.sex != ActorSex.Male && MaleOnlyThrone(kingdom)) return "female";
        if (ForeignRuler(kingdom, person._actor) || ForeignRuler(kingdom, person)) return "foreign";
        return person.sex != ActorSex.Male && !PersonalUnionService.AllowsFemaleSuccession(kingdom) ? "female" : "unfit";
    }

    // 议立新君的宗室人选池：先君以外、可以继位的宗亲(兄弟、叔侄、族人)，附亲疏(隔几代)
    // 世袭君主的宗族里没有可立之人时，族中远支记一位成年宗亲入谱(见 VirtualGenealogySystem.RecordKinsman)，住都城；
    // 只立男子的国记男子。共和、选举、强者继承等不按血缘的不补
    // force：调用方已经确认开列不出可立之人(议立、权臣废帝)。宗室池里还有人、却都不可立(女子、未成年、在别国为君)时
    // 以前照样不入谱，议立就走了"皇族绝嗣、天下无主"(核心实测"皇室活人 2、合法继承人 0")
    public static void EnsureKinsman(Kingdom kingdom, PersonalClanIdentity parent, bool force = false)
    {
        SpecificClan clan = parent?._specificClan;
        // 朝廷没有城的，记在天子住的那座城(见 HegemonCourt.SeatOf)
        City capital = kingdom?.capital ?? (HegemonCourt.IsLodgedCourt(kingdom) ? HegemonCourt.SeatOf(kingdom.GetEmpire()) : null);
        if (clan == null || capital?.data == null || capital.isRekt() ||
            !EmpireCraft.Scripts.Regimes.RegimeManager.IsMonarchy(kingdom.GetRegime()?.type) ||
            (!force && (PapacySystem.ElectsRuler(kingdom) || CollateralPool(kingdom, parent).Count > 0))) return;
        PersonalClanIdentity kinsman = VirtualGenealogySystem.RecordKinsman(clan, capital,
            MaleOnlyThrone(kingdom) ? ActorSex.Male : null);
        if (kinsman == null) return;
        NeoModLoader.services.LogService.LogInfo(
            $"[EmpireCraft][继承] {kingdom.GetKingdomName()} 宗室无人可立，{clan.name}远支宗亲 {kinsman.name}({kinsman.age} 岁)入谱");
    }

    public static List<(PersonalClanIdentity person, int kinship)> CollateralPool(Kingdom kingdom, PersonalClanIdentity parent)
    {
        var result = new List<(PersonalClanIdentity, int)>();
        if (kingdom == null || parent == null) return result;
        bool maleOnly = MaleOnlyThrone(kingdom);
        bool allowFemale = !maleOnly && PersonalUnionService.AllowsFemaleSuccession(kingdom);
        Dictionary<long, int> ancestors = Ancestors(parent);
        var people = new Dictionary<long, PersonalClanIdentity>();
        foreach (var pair in SpecificClanManager.GetSiblingsWithRelation(parent))
            if (pair.Item2 != null) people[pair.Item2.id] = pair.Item2;
        // 本宗与分出去的各支(受封诸王一系仍是宗室，见 ClanBranchSystem)，皇族世系也算
        var clans = SpecificClanManager.LineageClans(parent._specificClan);
        SpecificClan royal = kingdom.IsEmpire() ? kingdom.GetEmpire()?.EmpireSpecificClan : null;
        if (royal != null) foreach (SpecificClan member in SpecificClanManager.LineageClans(royal)) if (!clans.Contains(member)) clans.Add(member);
        IEnumerable<PersonalClanIdentity> clan = clans.SelectMany(member => member.SnapshotPeople());
        foreach (PersonalClanIdentity person in clan)
            if (person != null) people[person.id] = person;
        foreach (PersonalClanIdentity person in people.Values)
            if (IsEligibleRelative(person, parent, allowFemale, maleOnly) && !ReignsAsEmperor(person) &&
                !ForeignRuler(kingdom, person._actor) && !ForeignRuler(kingdom, person) &&
                !ZhouSuccession.OutsideHouse(kingdom, person, parent))
                result.Add((person, Kinship(person, ancestors)));
        // 先君的子孙不算旁支，照常；旁支入继先从藩王一系里找(见 PrinceLineage)
        var direct = result.Where(item => item.Item1.father == parent.id || item.Item1.mother == parent.id).ToList();
        if (direct.Count > 0) return result;
        return PrinceLineage.PreferPrinces(result, item => item.Item1);
    }

    // 出生先后(生日"11,062年5月20日")；解析不了按编号
    private static long BirthKey(PersonalClanIdentity person)
    {
        var match = global::System.Text.RegularExpressions.Regex.Match(person?.birthday ?? "", @"([\d,]+)年(\d+)月(\d+)日");
        if (!match.Success || !long.TryParse(match.Groups[1].Value.Replace(",", ""), out long year)) return long.MaxValue / 2 + (person?.id ?? 0) % 1000000;
        return year * 10000 + int.Parse(match.Groups[2].Value) * 100 + int.Parse(match.Groups[3].Value);
    }

    // 往上八代的祖先 → 隔几代
    internal static Dictionary<long, int> Ancestors(PersonalClanIdentity person)
    {
        var result = new Dictionary<long, int>();
        PersonalClanIdentity current = person;
        for (int generation = 0; current != null && generation <= 8; generation++)
        {
            result[current.id] = generation;
            current = current.father > 0 ? SpecificClanManager.getPerson(current.father) : null;
        }
        return result;
    }

    // 亲疏：两人各自往上几代到共同的祖先，合起来的代数(找不到算很远)
    internal static int Kinship(PersonalClanIdentity person, Dictionary<long, int> ancestors)
    {
        PersonalClanIdentity current = person;
        for (int up = 0; current != null && up <= 8; up++)
        {
            if (ancestors.TryGetValue(current.id, out int down)) return up + down;
            current = current.father > 0 ? SpecificClanManager.getPerson(current.father) : null;
        }
        return 99;
    }

    private static bool IsBornOfPrimarySpouse(PersonalClanIdentity parent, PersonalClanIdentity child)
    {
        long otherId = parent.sex == ActorSex.Male ? child.mother : child.father;
        if (otherId <= 0) return false;
        if (parent.lover.identity == otherId) return true;
        // 再婚不能把前任正妻所生的孩子全部降为非嫡。
        PersonalClanIdentity other = SpecificClanManager.getPerson(otherId);
        return other != null && !other.is_concubine && !parent.concubines.Any(pair => pair.identity == otherId);
    }

    private static (PersonView heir, string relation) CheckStrongestHeir(Kingdom kingdom, PersonalClanIdentity parent, bool childrenOnly,
        HashSet<long> skip)
    {
        IEnumerable<PersonalClanIdentity> pool = ChildrenOf(parent);
        if (!childrenOnly) pool = pool.Concat(SpecificClanManager.GetSiblingsWithRelation(parent).Select(pair => pair.Item2));
        bool maleOnly = MaleOnlyThrone(kingdom);
        var candidates = pool.Where(person => IsEligibleRelative(person, parent, false, maleOnly))
            // 政绩(没做过官的算零)，再看声望：虚拟族人按并回人口时记下的声望折算。以前没实体的一律排在最后
            .OrderByDescending(person => KinRoster.OnMap(person) ? person._actor.GetIdentity()?.TotalPerformance ?? 0d : 0d)
            .ThenByDescending(person => KinRoster.OnMap(person) ? person._actor.renown : VirtualGenealogySystem.VirtualRenown(person))
            .ThenByDescending(person => person.age).ThenBy(person => person.id);
        return (Pick(kingdom, candidates, parent, skip, out _),
            LM.Get(SuccessionLawType.强者继承法.ToString()).ColorString(pColor: new Color(0.6f, 0.05f, 0.05f)));
    }
}
