using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 宗室的生老病死(让王朝有起有落，不再代代父死子继、一帆风顺)：
//   · 寿数(真实年龄法则开着时，不看原版老死法则)：所有人按本人文化的科技时代定天年——石器平均四十六、中世纪五十五、
//     工业六十二、现代七十二、未来八十(标准差十，见 RealisticAgeSystem.MeanDeathAge)；
//     君主再按资质：明君 +3，庸弱 -3，昏聩 -5，暴虐 -4，荒淫 -10；按人定死，不会每年重掷；
//     成为君主、储君时已到或将到天年的(年长的大臣、宿将被立)按那时的年纪
//     另定余寿，即位后至少三年不寿终(见 RealisticAgeSystem.RoyalLifespan)；
//   · 老死每年过生日时检查(原版只在人物空闲时查，纯净地图、无小人模式下几乎查不到，实体活到一两百岁)；
//     真实年龄关着时这两种模式下按原版寿命曲线每年掷一次(见 RealisticAgeSystem.NativeAgeDeathDue)；
//   · 皇嗣夭折：君主、储君的子女与幼主，一岁内每年一成二，一到四岁四分，五到十四岁一分二，工业化、电气、计算机逐级减少；
//     储君、幼帝夭折记入史书；
//   · 生育：君主与储君一年半至多添一个孩子，在世子女至多十四个；约一成二的君主不育(按人定)——所以会有绝嗣，
//     要从兄弟、孙辈、旁支里找人继位(见 EmpireCraftKingdomBehCheckHeir)；
//   · 意外：皇帝每年有千分之六的机会意外身亡(坠马、落水、暴病、遇刺、雷击)，暴君多遇刺、荒淫之君多误服丹药或纵欲暴亡，
//     御驾亲征中流矢、出巡在外另加；身后朝野震动：天命正统下降、各城稳定下降、权臣趁势坐大，
//     新君年幼、生前没有册立储君、无人可继时更重；没有册立储君的还可能诸王争位(见 PrinceStruggleSystem)；
//   · 诸王就藩：君主成年、不是储君、不在朝任职的儿子不住都城，去自己的封地(没有封地就分到本国别的大城)——
//     都城出事不会一次把宗室死光；
//   · 补姓：在宗族里却没有姓的人(偶有起名漏了姓)，每年过生日时补上宗族的姓；
//   · 婚配与添丁(无小人、纯净地图模式)：原版人物的日常(找配偶、怀孕)在这两种模式下几乎不跑——实测一个世界四百多年、
//     三十多位皇帝只记到两次宗室生育，代代无嗣、群臣议立、换姓，一个朝代撑不过一百五十年(虚拟族谱的生育只管已转为
//     虚拟的族人，在位的君主、储君是实体，轮不到)。每年替原版办一次：君主、储君成年(西方封建制留给议婚，到
//     RoyalMarryLateAge 才在国内找)还没配偶的，从本国现有人物里挑一位异性(同种族、成年未婚、非近亲，名望高的优先；
//     不另落成新人)；成年、生母不过 RoyalBirthAgeMax 岁的，每年按 RoyalBirthChance 添一胎，按古代幼儿夭折(ChildhoodDeath)
//     掷过活下来的记入族谱为虚拟子嗣——平均成年子女四五个，
//     不生出实体，继位、分封要用时再落成(见 VirtualGenealogySystem.AddRoyalChild、RealizeHeir)；没有配偶的生母不入谱。
//     不育、一年半一胎、子女上限照旧(见 CanBirth，虚拟子女也算)；
//   · 后宫添丁(用户 2026-10-22"那么多妃子的情况下子嗣应该不可能少")：男君主、储君的妃嫔(族谱里的妾室，后宫官职选进来的，
//     见 OfficeSelector.TryGetHarem)各按自己的年龄、一年半一胎每年按 HaremBirthChance 生育，不受正妻那份间隔限制；
//     有后宫的君主子女上限放宽到 HaremMaxChildren；
//   · 不落成(2026-12-01)：没有实体的储君按族谱婚配添丁(见 TendVirtual)，没有实体的妃嫔按族谱生育(见 TendHarem)，
//     储君身故记入史书同实体储君(见 OnHeirDied)。
public static class RoyalHouseSystem
{
    private const float BirthIntervalYears = 1.5f;
    // 不育按人定：以前一成二，君主不育则后宫也无出，每八位君主就有一位注定绝嗣(群友 2026-11-22 "目前有君主绝嗣的问题")
    private const int MaxChildren = 14, InfertilePercent = 4;
    private const float MishapBase = 0.006f, MishapCampaign = 0.03f, MishapTour = 0.01f, MishapVice = 0.015f;
    private const int DeathsPerFrame = 30;

    private enum Fate { Age, Infant }

    private static readonly List<(Actor actor, Fate fate)> Pending = new();
    private static double _lastMonth = -1d;
    private static int _months;
    private static object _world;
    // 年结(每十二个月一回)：以前到期那一帧全做完(明清剧本一次一百六十多毫秒)，现在照原来的先后分帧推进(见 YearStages)
    private static readonly YearlySlices Yearly = new("宗室·年结");

    public static bool IsRoyal(Actor actor) =>
        actor?.data != null && !actor.isRekt() && (actor.IsRulerPerson() || actor.kingdom != null && actor.kingdom.GetHeir() == actor);

    private static bool Has(Actor actor, string tech) => Has(actor?.kingdom, tech);

    private static bool Has(Kingdom kingdom, string tech)
    {
        string culture = kingdom == null ? null : TechnologySystem.GetCultureOf(kingdom);
        return !string.IsNullOrEmpty(culture) && TechnologySystem.IsActiveFor(culture) && TechnologySystem.HasTech(culture, tech);
    }

    // 君主、储君的天年：与常人同按科技时代与按人散列(见 RealisticAgeSystem.NaturalDeathAge)，君主再按资质加减
    // (成为君主、储君时已近天年的另定，见 RealisticAgeSystem.RoyalLifespan)
    public static int RoyalDeathAge(Actor actor) =>
        RealisticAgeSystem.NaturalDeathAge(RealisticAgeSystem.Seed(actor), RoyalMeanDeathAge(actor));

    public static float RoyalMeanDeathAge(Actor actor)
    {
        float mean = RealisticAgeSystem.MeanDeathAge(actor);
        if (actor.IsRulerPerson())
            mean += RulerQualitySystem.Of(actor) switch
            {
                RulerQualitySystem.Grade.Wise => 3f,
                RulerQualitySystem.Grade.Weak => -3f,
                RulerQualitySystem.Grade.Fatuous => -5f,
                RulerQualitySystem.Grade.Tyrant => -4f,
                RulerQualitySystem.Grade.Dissolute => -10f,
                _ => 0f
            };
        return mean;
    }

    #region 每年过生日(ActorPatch.UpdateAge)

    public static void OnBirthday(Actor actor)
    {
        if (actor?.data == null || actor.isRekt() || !actor.isAlive() || !actor.isSapient()) return;
        RepairSurname(actor);
        // 真实年龄开着时按科技时代的天年(不看原版老死法则，见 RealisticAgeSystem.AgeDeathDue)；
        // 关着时按原版寿命曲线每年掷一次(只在纯净地图、无小人模式，见 RealisticAgeSystem.NativeAgeDeathDue)
        if (RealisticAgeSystem.Enabled ? RealisticAgeSystem.AgeDeathDue(actor) : RealisticAgeSystem.NativeAgeDeathDue(actor))
        {
            Pending.Add((actor, Fate.Age));
            return;
        }
        float infant = InfantMortality(actor);
        if (infant > 0f && UnityEngine.Random.value < infant) Pending.Add((actor, Fate.Infant));
    }

    private static float InfantMortality(Actor actor)
    {
        int age = actor.getAge();
        if (age >= 15) return 0f;
        // 已经即位、立了储的不再掷(同一份反馈"君主超低龄化")：虚拟皇嗣出生时已按幼儿夭折掷过一次(见 ChildDeathChance)，
        // 落成即位后每年再掷，幼主接连早夭、一朝连换几个娃娃皇帝，换到宗室无人
        if (IsRoyal(actor)) return 0f;
        // 父母按族谱认(落成的皇嗣与转成虚拟族人的父母，原版亲子关系接不上)
        PersonalClanIdentity self = actor.GetPersonalIdentity();
        bool royal = IsRoyal(actor) || (actor.getParents()?.Any(IsRoyal) ?? false) ||
                     self != null && new[] { self.father, self.mother }.Any(id => id > 0 &&
                         SpecificClanManager.getPerson(id) is PersonalClanIdentity parent && KinRoster.OnMap(parent) && IsRoyal(parent._actor));
        if (!royal) return 0f;
        float chance = age < 1 ? 0.12f : age < 5 ? 0.04f : 0.012f;
        if (Has(actor, "industrialization")) chance *= 0.6f;
        if (Has(actor, "electricity")) chance *= 0.6f;
        if (Has(actor, "computing")) chance *= 0.5f;
        return chance;
    }

    private static void RepairSurname(Actor actor)
    {
        // 华夏宗族的本宗族人姓本族的姓(见 SurnameInheritanceSystem.EnforceClanSurname)
        if (SurnameInheritanceSystem.EnforceClanSurname(actor.GetPersonalIdentity())) return;
        string clan = actor.GetPersonalIdentity()?._specificClan?.name;
        if (string.IsNullOrWhiteSpace(clan)) return;
        Name name = actor.GetModName();
        if (name == null || name.hasFamilyName(actor) || !name.hasFirstName(actor)) return;
        actor.SetFamilyName(clan);
        name.SetName(actor);
    }

    #endregion

    #region 生育

    #region 婚配与添丁(无小人、纯净地图模式)

    private const int RoyalMarryAge = 16, RoyalMarryLateAge = 22, RoyalMarryMaxAge = 55, ConsortMaxAge = 40, RoyalBirthAgeMax = 45,
        RoyalFatherAgeMax = 60;
    // 每年添丁的机会；虚拟子嗣只有老死一种死法，出生时就按古代幼儿夭折掷一次(约三分之一活不到成年，
    // 工业化、电气、计算机逐级降低，同 InfantMortality)：一位君主平均成年子女四五个
    private const float RoyalBirthChance = 0.25f, ChildhoodDeath = 0.34f;
    // 后宫每位妃嫔每年添丁的机会；有后宫的君主在世子女上限
    private const float HaremBirthChance = 0.2f;
    private const int HaremMaxChildren = 40, HeirlessAge = 30;

    private static void RoyalFamily(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || !kingdom.HasRulerPerson() ||
            !EmpireCraft.Scripts.Regimes.RegimeManager.IsMonarchy(kingdom.GetRegime()?.type)) return;
        // 君主没有实体的(君主改纯数据，见 KingdomRulers)：同没有实体的储君，按族谱婚配添丁
        Actor king = kingdom.RulerBody();
        if (king != null) Tend(kingdom, king);
        else if (kingdom.RulerPerson() is { Virtual: true, Identity: not null } bodiless) TendVirtual(kingdom, bodiless.Identity);
        // 西方君主的外遇所出(见 WedlockSystem)：生母是外人，只照寻常幼儿夭折，不带正室那一家的体弱
        PersonView ruler = kingdom.RulerPerson();
        if (WedlockSystem.Strays(kingdom, ruler) && UnityEngine.Random.value >= ChildhoodDeath * ChildDeathRelief(kingdom))
            VirtualGenealogySystem.AddRoyalChild(ruler.Identity, null, KinRoster.CityOf(ruler.Identity) ?? kingdom.capital);
        Actor heir = kingdom.HasHeir() ? kingdom.GetHeir() : null;
        if (heir != null && heir != king) Tend(kingdom, heir);
        // 没有实体的储君(立储不落成)：按族谱婚配添丁，不落成(见 TendVirtual)
        else if (heir == null)
        {
            PersonView heirPerson = kingdom.GetHeirPerson();
            if (heirPerson.Virtual && heirPerson.Identity != null) TendVirtual(kingdom, heirPerson.Identity);
            // 名望年入同地图上的储君(见 RenownSystem.YearlyVirtualHeir)
            RenownSystem.YearlyVirtualHeir(kingdom);
        }
    }

    // 君主、储君族谱上在世的正室没有实体(没有实体的储君按族谱娶的，即位落成以后；见 TendVirtual、GentrySystem.WedVirtual)：
    // 要她入宫(婚配添丁、立为皇后)时才落成，落成时与君主接上原版的夫妻关系(见 VirtualGenealogySystem.Realize)；
    // 落成不了、复核不过的并回人口，返回空
    public static Actor PresentSpouse(Actor royal)
    {
        if (royal?.data == null || royal.isRekt() || !royal.isAlive()) return null;
        PersonalClanIdentity self = royal.GetPersonalIdentity();
        PersonalClanIdentity spouse = self != null && self.hasLover() ? SpecificClanManager.getPerson(self.lover.identity) : null;
        // 按族谱对方的正室(正夫)确是这位君主才落成：旧档配偶链接一头记着、一头没有的，落成后复核不过又并回，年年空转
        if (!KinRoster.Virtual(spouse) || spouse.lover.identity != self.id) return null;
        Actor actor = KinRoster.RealizeFirst(new[] { spouse }, candidate => candidate.isAlive() &&
                                                                           (candidate.lover == null || candidate.lover == royal), 1);
        if (actor == null) return null;
        if (royal.lover != actor) royal.becomeLoversWith(actor);
        // 入宫：住到君主身边
        if (royal.kingdom != null && actor.kingdom != royal.kingdom) actor.joinKingdom(royal.kingdom);
        if (royal.city != null && actor.city != royal.city) actor.joinCity(royal.city);
        return actor;
    }

    // 没有实体的储君(2026-12-01 立储不落成，即位才落成)：以前婚配添丁只管地图上的人，虚拟储君即位前不婚不育，
    // 嫡长孙承重几乎出不来。照 Tend 的规矩按族谱办、都不落成——成年还没配偶的从京城大族的虚拟族人里挑一位
    // (一个合适的都没有就在京城一家大族里新记一位适龄的入谱)按族谱成婚；添丁记入族谱为虚拟子嗣，配偶的年纪看族谱。
    // 不育、一年半一胎(记在族谱上，即位落成时接过去)、子女上限、出生夭折都照旧
    private static void TendVirtual(Kingdom kingdom, PersonalClanIdentity royal)
    {
        if (!KinRoster.Virtual(royal) || royal._specificClan == null || World.world == null) return;
        int age = royal.age;
        PersonalClanIdentity lover = royal.hasLover() ? SpecificClanManager.getPerson(royal.lover.identity) : null;
        if (lover != null && !lover.is_alive) lover = null;
        int from = RoyalMarriageSystem.Applies(kingdom) ? RoyalMarryLateAge : RoyalMarryAge;
        if (lover == null && age >= from && age <= RoyalMarryMaxAge)
        {
            PersonalClanIdentity spouse = FindVirtualConsort(kingdom, royal);
            if (spouse != null && VirtualGenealogySystem.Wed(royal, spouse)) lover = spouse;
        }
        bool queen = royal.sex == ActorSex.Female;
        // 没有实体的君主也有后宫(君主改纯数据以后这里只算正室，妃嫔再不生育，皇帝断后；群友 2026-12-16 "好多断代的皇帝")
        if (!queen && age >= RoyalMarryAge) TendVirtualHarem(kingdom, royal, age);
        if (age < RoyalMarryAge || lover != null && lover.age < RoyalMarryAge) return;
        if (!queen && lover != null && lover.age > RoyalBirthAgeMax && LivingChildren(royal) == 0) lover = null;
        if (queen ? age > RoyalBirthAgeMax : lover != null ? lover.age > RoyalBirthAgeMax : age > RoyalFatherAgeMax) return;
        float chance = age >= HeirlessAge && LivingChildren(royal) == 0 ? RoyalBirthChance * 2f : RoyalBirthChance;
        if (lover == null && WedlockSystem.Enough(kingdom, royal)) return;
        if (!CanBirth(royal) || UnityEngine.Random.value >= chance) return;
        // 这一胎算数(一年半内不再添丁)；夭折的不入谱
        royal.virtual_last_birth = World.world.getCurWorldTime();
        if (UnityEngine.Random.value < ChildDeathChance(kingdom, royal)) return;
        VirtualGenealogySystem.AddRoyalChild(royal, lover, KinRoster.CityOf(royal) ?? kingdom.capital);
    }

    // 给没有实体的储君说亲(同 FindConsort 的后一半，不落成)：京城大族里成年未婚、同种族、不是近亲的虚拟族人，声望高的在前；
    // 一个都没有就在京城不是皇族世系的头一家大族里新记一位适龄的入谱
    private static PersonalClanIdentity FindVirtualConsort(Kingdom kingdom, PersonalClanIdentity royal)
    {
        City capital = kingdom.capital;
        if (capital?.data == null || capital.isRekt()) return null;
        List<SpecificClan> magnates = VirtualGenealogySystem.MagnatesOf(capital);
        PersonalClanIdentity best = magnates.SelectMany(clan => clan.LivingPeople)
            .Where(person => KinRoster.Virtual(person) && person.sex != royal.sex && !person.is_concubine &&
                             person.age >= RoyalMarryAge && person.age <= ConsortMaxAge && person.IsFreeToMarry(-2L) &&
                             person.species == royal.species && !KinshipRules.AreCloseKin(royal, person))
            .OrderByDescending(VirtualGenealogySystem.VirtualRenown).ThenBy(person => person.id).FirstOrDefault();
        if (best != null) return best;
        SpecificClan host = magnates.FirstOrDefault(clan => !SpecificClanManager.SameLineage(clan, royal._specificClan));
        if (host == null) return null;
        int oldest = Math.Max(RoyalMarryAge, Math.Min(ConsortMaxAge, royal.age));
        return VirtualGenealogySystem.RecordSpouse(host, capital, royal.sex == ActorSex.Male ? ActorSex.Female : ActorSex.Male,
            UnityEngine.Random.Range(RoyalMarryAge, oldest + 1), royal.species);
    }

    private static void Tend(Kingdom kingdom, Actor royal)
    {
        if (royal?.data == null || royal.isRekt() || !royal.isAlive() || !royal.isSapient()) return;
        int age = royal.getAge();
        Actor lover = royal.lover;
        if (lover?.data == null || lover.isRekt() || !lover.isAlive()) lover = null;
        // 族谱上在世的正室还没有实体(没有实体的储君按族谱娶的，即位落成后)：这就入宫，落成接上夫妻，不另娶
        if (lover == null) lover = PresentSpouse(royal);
        // 婚配：成年还没配偶的，从本国现有人物里挑一位(不另落成新人)
        int from = RoyalMarriageSystem.Applies(kingdom) ? RoyalMarryLateAge : RoyalMarryAge;
        if (lover == null && age >= from && age <= RoyalMarryMaxAge)
        {
            lover = FindConsort(kingdom, royal);
            if (lover != null) royal.becomeLoversWith(lover);
            // 西方王室没有正室，所出都是私生(见 WedlockSystem)：眼下挑不出人的，照没有实体的储君从京城大族里说一位
            else if (WedlockSystem.Applies(kingdom) && royal.GetPersonalIdentity() is { } self && FindVirtualConsort(kingdom, self) is { } bride &&
                     VirtualGenealogySystem.Wed(self, bride)) lover = PresentSpouse(royal);
        }
        // 添丁：记入族谱为虚拟子嗣。生母的年龄：君主是女子看她自己，否则看配偶；没有配偶的按宫人所出，
        // 父亲不过 RoyalFatherAgeMax 岁
        // 后宫各妃嫔自己算，不受正妻年纪、正妻那份间隔的限制
        if (royal.data.sex != ActorSex.Female && age >= RoyalMarryAge) TendHarem(royal, age, lover);
        if (age < RoyalMarryAge || lover != null && lover.getAge() < RoyalMarryAge) return;
        bool queen = royal.data.sex == ActorSex.Female;
        // 正室年老又膝下无子：按宫人所出
        if (!queen && lover != null && lover.getAge() > RoyalBirthAgeMax && LivingChildren(royal) == 0) lover = null;
        if (queen ? age > RoyalBirthAgeMax : lover != null ? lover.getAge() > RoyalBirthAgeMax : age > RoyalFatherAgeMax) return;
        // 无子求嗣：三十岁以上还没有在世的子女，添丁的机会加倍
        float chance = age >= HeirlessAge && LivingChildren(royal) == 0 ? RoyalBirthChance * 2f : RoyalBirthChance;
        if (lover == null && WedlockSystem.Enough(kingdom, royal.GetPersonalIdentity())) return;
        if (!CanBirth(royal) || lover != null && !CanBirth(lover) || UnityEngine.Random.value >= chance) return;
        // 这一胎算数(一年半内不再添丁)；夭折的不入谱
        NoteBirth(royal, lover);
        if (UnityEngine.Random.value < ChildDeathChance(royal)) return;
        VirtualGenealogySystem.AddRoyalChild(royal, lover);
    }

    // 古代幼儿夭折(出生时掷一次)，工业化、电气、计算机逐级降低
    private static float ChildDeathChance(Actor royal) => ChildDeathChance(royal?.kingdom, royal?.GetPersonalIdentity());

    private static float ChildDeathChance(Kingdom kingdom, PersonalClanIdentity royal)
    {
        float death = ChildhoodDeath * ChildDeathRelief(kingdom);
        return 1f - (1f - death) * (1f - WesternChildDeath(kingdom, royal));
    }

    private static float ChildDeathRelief(Kingdom kingdom)
    {
        float relief = 1f;
        if (Has(kingdom, "industrialization")) relief *= 0.6f;
        if (Has(kingdom, "electricity")) relief *= 0.6f;
        if (Has(kingdom, "computing")) relief *= 0.5f;
        return relief;
    }

    // 西方王室另加的夭折(2026-12-27 用户"要")：以前君主身后平均六个子女，绝嗣不到一成，联姻结不出共主。
    // 按家分轻重(见 WesternRules.ChildDeath)；族谱年结给王室各房添的丁也过这一道(见 VirtualGenealogySystem.SettleBirth)
    public static float WesternChildDeath(Kingdom kingdom, PersonalClanIdentity parent) =>
        parent == null || !WesternRealm.Applies(kingdom) ? 0f
            : WesternRules.Config.ChildDeath(parent.id) * ChildDeathRelief(kingdom);

    // 后宫添丁：每位妃嫔(活着、女子、16~45 岁、能生育)按自己的一年半一胎、每年 HaremBirthChance；正妻另算(见上)
    private static void TendHarem(Actor royal, int age, Actor wife)
    {
        // 世界法则关了后宫：妃嫔(含没有实体的)都不再添丁(2026-12-08 用户：世界法则不生效)
        if (!OfficeSelector.HaremAllowed) return;
        if (age > RoyalFatherAgeMax || Infertile(royal)) return;
        PersonalClanIdentity person = royal.GetPersonalIdentity();
        if (person?.concubines == null || person.concubines.Count == 0) return;
        int living = LivingChildren(royal);
        double now = World.world.getCurWorldTime();
        foreach ((long _, long id) in person.concubines.ToList())
        {
            if (living >= HaremMaxChildren) return;
            PersonalClanIdentity consortPerson = SpecificClanManager.getPerson(id);
            // 妃嫔转成了虚拟族人：在本国的按族谱生育(规矩同下)，不落成(以前为添丁落成一次，之后一直留在地图上)
            if (!KinRoster.OnMap(consortPerson))
            {
                if (KinRoster.Virtual(consortPerson) && KinRoster.KingdomOf(consortPerson) == royal.kingdom &&
                    VirtualConsortConceives(royal.kingdom, royal.GetPersonalIdentity(), consortPerson, now) &&
                    VirtualGenealogySystem.AddRoyalChild(royal, consortPerson)) living++;
                continue;
            }
            Actor consort = consortPerson._actor;
            if (consort?.data == null || consort.isRekt() || !consort.isAlive() || consort == wife ||
                consort.data.sex != ActorSex.Female || Infertile(consort)) continue;
            int consortAge = consort.getAge();
            if (consortAge < RoyalMarryAge || consortAge > RoyalBirthAgeMax) continue;
            double last = consort.GetOrCreate().last_royal_birth;
            if (last >= 0d && now >= last && Date.getYearsSince(last) < BirthIntervalYears) continue;
            if (UnityEngine.Random.value >= HaremBirthChance) continue;
            consort.GetOrCreate().last_royal_birth = now;
            if (UnityEngine.Random.value < ChildDeathChance(royal)) continue;
            if (VirtualGenealogySystem.AddRoyalChild(royal, consort)) living++;
        }
    }

    // 没有实体的君主、储君的后宫：规矩同 TendHarem，双方都按族谱
    private static void TendVirtualHarem(Kingdom kingdom, PersonalClanIdentity royal, int age)
    {
        if (!OfficeSelector.HaremAllowed || age > RoyalFatherAgeMax || royal.concubines == null || royal.concubines.Count == 0 || Infertile(royal)) return;
        int living = LivingChildren(royal);
        double now = World.world.getCurWorldTime();
        foreach ((long _, long id) in royal.concubines.ToList())
        {
            if (living >= HaremMaxChildren) return;
            PersonalClanIdentity consort = SpecificClanManager.getPerson(id);
            if (consort?.is_alive == true && KinRoster.KingdomOf(consort) == kingdom && VirtualConsortConceives(kingdom, royal, consort, now) &&
                VirtualGenealogySystem.AddRoyalChild(royal, consort, KinRoster.CityOf(royal) ?? kingdom.capital)) living++;
        }
    }

    // 指定添丁(群友 2026-12-16 "能不能加一个指定繁衍？现在有好多断代的皇帝")：手机上君主求嗣、人物家世页的添丁都走这里。
    // 生母依次取在世适龄的正室、妃嫔，都没有的按宫人所出；女子自己要在适龄。不看不育、不看间隔，孩子记入族谱
    public static bool CanBeget(PersonalClanIdentity person) =>
        person is { is_alive: true } && person._specificClan != null && person.age >= RoyalMarryAge &&
        person.age <= (person.sex == ActorSex.Female ? RoyalBirthAgeMax : RoyalFatherAgeMax) && LivingChildren(person) < HaremMaxChildren;

    public static bool Beget(PersonalClanIdentity person)
    {
        if (!CanBeget(person)) return false;
        bool Fit(PersonalClanIdentity mate) => mate?.is_alive == true && mate.sex != person.sex && mate.age >= RoyalMarryAge &&
                                               mate.age <= (mate.sex == ActorSex.Female ? RoyalBirthAgeMax : RoyalFatherAgeMax);
        PersonalClanIdentity partner = person.hasLover() ? SpecificClanManager.getPerson(person.lover.identity) : null;
        if (!Fit(partner)) partner = person.concubines?.Select(pair => SpecificClanManager.getPerson(pair.Item2)).FirstOrDefault(Fit);
        return VirtualGenealogySystem.AddRoyalChild(person, partner, KinRoster.CityOf(person) ?? KinRoster.KingdomOf(person)?.capital);
    }

    // 没有实体的妃嫔这一年怀没怀上(按族谱：女子、16~45 岁、能生育、一年半一胎、每年 HaremBirthChance，同 TendHarem)：
    // 怀上了记下时间(记在族谱上)，出生夭折的不算
    private static bool VirtualConsortConceives(Kingdom kingdom, PersonalClanIdentity royal, PersonalClanIdentity consort, double now)
    {
        if (consort.sex != ActorSex.Female || Infertile(consort)) return false;
        int consortAge = consort.age;
        if (consortAge < RoyalMarryAge || consortAge > RoyalBirthAgeMax) return false;
        double last = consort.virtual_last_birth;
        if (last >= 0d && now >= last && Date.getYearsSince(last) < BirthIntervalYears) return false;
        if (UnityEngine.Random.value >= HaremBirthChance) return false;
        consort.virtual_last_birth = now;
        return UnityEngine.Random.value >= ChildDeathChance(kingdom, royal);
    }

    // 约一成二的人不育(按人定，不会每年重掷)
    private static bool Infertile(Actor actor) =>
        ((ulong)actor.id * 0xD6E8FEB86659FD93UL >> 40) % 100UL < InfertilePercent;

    // 没有实体的人按族谱身份定
    private static bool Infertile(PersonalClanIdentity person) =>
        ((ulong)person.id * 0xD6E8FEB86659FD93UL >> 40) % 100UL < InfertilePercent;

    // 在世子女(实体与虚拟子嗣取多的那个)
    private static int LivingChildren(Actor parent)
    {
        int living = parent.getChildren(false)?.Count(child => child?.data != null && !child.isRekt() && child.isAlive()) ?? 0;
        PersonalClanIdentity person = parent.GetPersonalIdentity();
        if (person?.children != null)
            living = Math.Max(living, LivingChildren(person));
        return living;
    }

    private static int LivingChildren(PersonalClanIdentity person) =>
        person.children?.Count(id => SpecificClanManager.getPerson(id)?.is_alive == true) ?? 0;

    // 没有实体的储君还能不能添孩子(按族谱，同 CanBirth)
    private static bool CanBirth(PersonalClanIdentity parent)
    {
        if (Infertile(parent)) return false;
        double last = parent.virtual_last_birth;
        if (last >= 0d && World.world.getCurWorldTime() >= last && Date.getYearsSince(last) < BirthIntervalYears) return false;
        // 关了后宫法则按常数上限(2026-12-08 用户：世界法则不生效)
        bool harem = OfficeSelector.HaremAllowed && parent.concubines?.Count > 0;
        return LivingChildren(parent) < (harem ? HaremMaxChildren : MaxChildren);
    }

    // 本国在世的人物里挑配偶：异性、同种族、成年未婚、非近亲，名望高的优先
    private static Actor FindConsort(Kingdom kingdom, Actor royal)
    {
        Actor best = null;
        if (kingdom.units == null) return null;
        foreach (Actor candidate in kingdom.units)
        {
            if (candidate?.data == null || candidate == royal || candidate.isRekt() || !candidate.isAlive() ||
                candidate.IsRulerPerson() || candidate.lover != null && !candidate.lover.isRekt() && candidate.lover.isAlive() ||
                candidate.data.sex == royal.data.sex || candidate.asset != royal.asset ||
                candidate.getAge() < RoyalMarryAge || candidate.getAge() > ConsortMaxAge || Kin(royal, candidate)) continue;
            // 族谱上已婚的(配偶没有实体，原版 lover 是空的)、做了妃嫔的不选：纯净地图下地图上多是为办事落成的人，配偶多半并回在人口里
            PersonalClanIdentity married = candidate.GetPersonalIdentity();
            if (married != null && (married.hasLover() || married.is_concubine)) continue;
            if (best == null || candidate.renown > best.renown) best = candidate;
        }
        if (best != null) return best;
        // 纯净地图下本国地图上没几个人：京城大族里成年未婚、不是近亲的虚拟族人，声望(并回人口时记下的)高的落成一位
        // (这就成婚入宫：落成后照实体复核，不合格的当场并回人口)
        PersonalClanIdentity self = royal.GetPersonalIdentity();
        IEnumerable<PersonalClanIdentity> pool = VirtualGenealogySystem.MagnatesOf(kingdom.capital)
            .SelectMany(clan => clan.LivingPeople)
            .Where(person => KinRoster.Virtual(person) && person.sex != royal.data.sex && !person.is_concubine &&
                             person.age >= RoyalMarryAge && person.age <= ConsortMaxAge && person.IsFreeToMarry(-2L) &&
                             person.species == royal.asset?.id && !KinshipRules.AreCloseKin(self, person))
            .OrderByDescending(VirtualGenealogySystem.VirtualRenown).ThenBy(person => person.id);
        return KinRoster.RealizeFirst(pool, candidate => candidate.isAlive() && candidate.lover == null && !Kin(royal, candidate), 1);
    }

    private static bool Kin(Actor a, Actor b)
    {
        // 族谱上的近亲(父母转成了虚拟族人时原版 getParents 找不到)
        if (KinshipRules.AreCloseKin(a, b)) return true;
        List<Actor> parentsA = a.getParents()?.Where(parent => parent != null).ToList() ?? new List<Actor>();
        List<Actor> parentsB = b.getParents()?.Where(parent => parent != null).ToList() ?? new List<Actor>();
        return parentsA.Contains(b) || parentsB.Contains(a) || parentsA.Any(parentsB.Contains);
    }

    #endregion

    // 君主、储君还能不能添孩子：不育的不能，一年半内添过的不能，在世子女满了不能
    public static bool CanBirth(Actor parent)
    {
        if (!IsRoyal(parent)) return true;
        if (Infertile(parent)) return false;
        double last = parent.GetOrCreate().last_royal_birth;
        if (last >= 0d && World.world.getCurWorldTime() >= last && Date.getYearsSince(last) < BirthIntervalYears) return false;
        // 虚拟子嗣也算(见 VirtualGenealogySystem.AddRoyalChild)；有后宫的上限放宽
        // 关了后宫法则按常数上限(2026-12-08 用户：世界法则不生效)
        bool harem = OfficeSelector.HaremAllowed && parent.GetPersonalIdentity()?.concubines?.Count > 0;
        return LivingChildren(parent) < (harem ? HaremMaxChildren : MaxChildren);
    }

    // 添了孩子(BabyHelperPatch.MakeBaby)：记下君主、储君添孩子的时间
    public static void NoteBirth(Actor parent1, Actor parent2)
    {
        double now = World.world.getCurWorldTime();
        if (IsRoyal(parent1)) parent1.GetOrCreate().last_royal_birth = now;
        if (IsRoyal(parent2)) parent2.GetOrCreate().last_royal_birth = now;
    }

    #endregion

    #region 每帧调度

    public static void Tick()
    {
        if (World.world == null) return;
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            Pending.Clear();
            Yearly.Cancel();
            _lastMonth = -1d;
            _months = 0;
        }
        Flush();
        double now = World.world.getCurWorldTime();
        if (_lastMonth >= 0d && now >= _lastMonth && Date.getMonthsSince(_lastMonth) < 1) return;
        bool first = _lastMonth < 0d;
        _lastMonth = now;
        if (first) return;
        // 上一回的年结还没推完(极少)：先做完，月结照旧排在它后面
        if (Yearly.Running) Yearly.Drain();
        try
        {
            PrinceStruggleSystem.Monthly();
            SuccessionCouncilSystem.Monthly();
            EmpirePartitionSystem.Monthly();
            // 受禅满了期限的旧君定下场(见 FallenDynastySystem)
            FallenDynastySystem.Monthly();
            CityStateService.EnforceOneCity();
            TribalFissionService.EnforceOneCity();
            TribalAssemblySystem.Monthly();
            RoyalMarriageSystem.Monthly();
            // 西方：反霸同盟援战、恶名衰减、共主日久(见 WesternRealm)
            WesternRealm.Monthly();
            // 西方王国的王位之争：站边、交兵、定局(见 ThroneWarSystem)
            ThroneWarSystem.Monthly();
            // 西方王国的等级会议与贵族联盟(见 EstatesSystem)
            EstatesSystem.Monthly();
            // 西方王国的幼主与摄政：推摄政、还政、起兵(见 RegencySystem)
            RegencySystem.Monthly();
            // 两派教会的内战收场(见 ConfessionSystem)
            ConfessionSystem.Monthly();
            // 罗马的同盟战争收场(见 CivicSystem)
            CivicSystem.Monthly();
            // 东罗马军区起兵收场(见 ThemeSystem)
            ThemeSystem.Monthly();
            // 私掠船出海(见 PrivateerSystem)
            PrivateerSystem.Monthly();
            ChivalrySystem.Monthly();
            // 国王朝圣：到日子回来(见 RelicSystem)
            RelicSystem.Monthly();
            // 伯爵们应召服役、期满回家(见 FeudalService)
            FeudalService.Monthly();
            // 城堡：城丢了照样守，围困、献堡、筑与拆(见 CastleSystem)
            CastleSystem.Monthly();
            // 农奴：劳役代金、逃进市镇、疫后松紧、起事(见 SerfdomSystem)
            SerfdomSystem.Monthly();
            // 修道院与大学：捐建、扩建、没收、出学者(见 AbbeySystem)；维京出海：劫掠、买平安、越冬落脚(见 VikingSystem)
            AbbeySystem.Monthly();
            // 文艺复兴与赞助：兴起、延揽名家、作品(见 RenaissanceSystem)
            RenaissanceSystem.Monthly();
            VikingSystem.Monthly();
            // 蛮族迁徙：熬不住就往帝国边上走，受安置当同盟军或硬闯，坐大了自立(见 WandererSystem)
            WandererSystem.Monthly();
            // 没有地盘的流军：流窜、劫掠、受剿抚、占地为王(见 StrayArmies)
            StrayArmies.Monthly();
            // 圣战打下的地分完了，骑士团立国(见 PapacySystem.OrderCharter)
            PapacySystem.StepCharters();
            // 西方的市镇、商盟、佣兵(见 Merchants)
            Merchants.Monthly();
            WarlordEraSystem.FounderCapitulation();
            if (++_months % 12 != 0) return;
            Yearly.StartStages(YearStages);
        }
        catch (Exception exception)
        {
            NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][宗室] 结算失败: {exception.Message}");
        }
    }

    // 年结各项，照原来的先后：各帝国逐个一段，诸王就藩逐国，其后食邑、质子、恩怨各一项，志向逐人(一帧过完全世界的人明清二十多毫秒)，婚配添丁逐国。
    // 名单轮到那一项才点；分帧时轮到的帝国、国家可能已经除名了(点名单时都在)，除了名的不做(当帧做完时也点不到它)。
    // 一项出错照旧停下本年余下的(以前整段包在一个 try 里，见 YearlySlices)
    private static SliceStages YearStages()
    {
        // 志向：兼任官职又在派系里的没有实体的人一轮只过一遍
        var seen = new HashSet<long>();
        return new SliceStages()
        .Each(() => ModClass.EMPIRE_MANAGER?.ToList() ?? new List<Empire>(), EmpireYear)
        .Each(Kingdoms, kingdom =>
        {
            if (Alive(kingdom)) Enfeoff(kingdom);
        })
        // 食邑之爵：承袭、除爵、借故夺爵(见 CityPeerageSystem)
        .Then(CityPeerageSystem.Yearly)
        // 质子：即位、身故、宗属关系没了(见 HostageSystem)
        .Then(HostageSystem.Yearly)
        // 个人恩怨：构陷、复仇、投敌(见 PersonalTieSystem)；志向(见 AmbitionSystem)
        .Then(PersonalTieSystem.Yearly)
        .Each(AmbitionSystem.Units, AmbitionSystem.YearlyOne)
        .Each(AmbitionSystem.VirtualPeople, person => AmbitionSystem.YearlyVirtualOne(person, seen))
        // 婚姻无效、准正(见 WedlockSystem)
        .Each(Kingdoms, kingdom =>
        {
            if (Alive(kingdom)) WedlockSystem.Yearly(kingdom);
        })
        // 摄政的势力、篡位、国王夺权(见 RegencySystem)
        .Each(Kingdoms, kingdom =>
        {
            if (Alive(kingdom)) RegencySystem.Yearly(kingdom);
            if (Alive(kingdom)) ChivalrySystem.TourneyYear(kingdom);
            if (Alive(kingdom)) RelicSystem.Yearly(kingdom);
            if (Alive(kingdom)) JusticeSystem.Yearly(kingdom);
            // 绝对王权的宫廷(见 EstatesSystem.Showdown)
            if (Alive(kingdom)) EstatesSystem.Yearly(kingdom);
            if (Alive(kingdom)) ConfessionSystem.Yearly(kingdom);
        })
        // 罗马的公民权与竞技(见 CivicSystem)；希腊的盟会、内争、殖民城，几年一届的赛会(见 PolisSystem)
        .Each(Kingdoms, kingdom =>
        {
            if (Alive(kingdom)) CivicSystem.Yearly(kingdom);
            if (Alive(kingdom)) AgrarianSystem.Yearly(kingdom);
            if (Alive(kingdom)) ThemeSystem.Yearly(kingdom);
            if (Alive(kingdom)) PolisSystem.Yearly(kingdom);
        })
        .Then(PolisSystem.Festival)
        // 西方各国争商路(见 PrivateerSystem)
        .Then(PrivateerSystem.Rivalries)
        // 种姓：先整个文明结一回，再逐邦(见 CasteSystem)
        .Then(CasteSystem.YearlyCivs)
        .Each(Kingdoms, CasteSystem.YearlyRealm)
        .Each(() => CityPopulationSystem.AbstractPopulationEnabled || PureMapMode.Enabled ? Kingdoms() : new List<Kingdom>(), RoyalFamily);
    }

    private static List<Kingdom> Kingdoms() => World.world?.kingdoms?.list?.ToList() ?? new List<Kingdom>();

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    private static void EmpireYear(Empire empire)
    {
        if (empire?.data == null || !empire.isAlive() || RepublicSystem.IsRepublic(empire)) return;
        Mishap(empire);
        PrinceStruggleSystem.Yearly(empire);
        PrinceStruggleSystem.YearlyPrinces(empire);
        // 皇帝自己册立储君(见 HeirNamingSystem)
        HeirNamingSystem.Yearly(empire);
        // 东宫属官、太子监国(见 EasternPalace)
        EasternPalace.Yearly(empire);
        // 宠臣专权(见 FavouriteSystem)
        FavouriteSystem.Yearly(empire);
        EmpirePartitionSystem.Yearly(empire);
        PrinceLineage.GrantPrinces(empire);
        // 公主封号、封国请立世子(见 RoyalStyle、FiefHeirSystem)
        PrinceLineage.GrantPrincesses(empire);
        FiefHeirSystem.Yearly(empire);
    }

    // 过生日时排下的生死，分帧执行(不在原版逐人更新年龄的循环里杀人)
    private static void Flush()
    {
        int done = 0;
        while (Pending.Count > 0 && done < DeathsPerFrame)
        {
            (Actor actor, Fate fate) = Pending[Pending.Count - 1];
            Pending.RemoveAt(Pending.Count - 1);
            if (actor?.data == null || actor.isRekt() || !actor.isAlive()) continue;
            done++;
            Empire empire = actor.kingdom?.GetEmpire();
            bool emperor = empire?.data != null && KingdomRulers.IsRulerOf(PersonView.Of(actor), empire.CoreKingdom);
            Kingdom core = emperor ? empire.CoreKingdom : null;
            PersonView heir = core != null ? core.GetHeirPerson() : default;
            bool designated = core != null && core.HasDesignatedHeir();
            if (fate == Fate.Age)
            {
                if (IsRoyal(actor)) RealisticAgeSystem.LogRoyalDeath(actor, "年度检查");
                actor.getHitFullHealth(AttackType.Age);
                // 寿终而没有册立储君：诸子也可能相争
                if (emperor && !designated && !actor.isAlive()) PrinceStruggleSystem.QueueContest(empire, 0.6f);
                continue;
            }
            // 夭折：幼帝记入史书，朝局动荡；储君夭折由身故入口记(见 OnHeirDied)
            Empire realm = actor.kingdom?.GetEmpire();
            if (emperor && realm?.data != null)
            {
                string text = string.Format(LM.Get("royal_child_emperor_died"), actor.getName());
                realm.RecordHistory(directContent: text, actorId: actor.id);
                TranslateHelper.LogEventMessage(text, realm.CoreKingdom);
            }
            BiographySystem.Kill(actor, LM.Get("death_cause_child"));
            if (emperor) Turmoil(empire, heir, designated);
        }
    }

    // 储君身故(人物身故统一入口 PersonDeath 调，地图上有没有实体都一样；立储不落成以后储君多是虚拟族人)：只记帝国储君
    // (帝国核心国的储君)——记入帝国史书，十五岁以下记"储君某夭折"上屏幕，成年的记"储君某薨"只进史书与日志、不上屏。
    // 封国、独立王国的储君不记(文案没有国名，各国一记就刷屏)。储位由身故入口作废、继承检查另立。
    // 按族谱身份认储君；没有族谱身份的(官员入继)按单位编号
    public static void OnHeirDied(long identityId, long actorId, string name, int age)
    {
        if (identityId <= 0 && actorId <= 0 || ModClass.EMPIRE_MANAGER == null) return;
        foreach (Empire realm in ModClass.EMPIRE_MANAGER)
        {
            Kingdom core = realm?.data == null || realm.IsArchived() ? null : realm.CoreKingdom;
            if (core?.data == null || core.isRekt()) continue;
            var data = core.GetOrCreate();
            bool heir = data.heir_identity > 0 ? data.heir_identity == identityId : actorId > 0 && data.HeirID == actorId;
            if (!heir) continue;
            bool infant = age < 15;
            string text = string.Format(LM.Get(infant ? "royal_heir_died" : "royal_heir_died_adult"), name);
            realm.RecordHistory(directContent: text, actorId: actorId);
            if (infant) TranslateHelper.LogEventMessage(text, core);
            else TranslateHelper.LogEventOnly(text, core);
            return;
        }
    }

    #endregion

    #region 意外与动荡

    private static void Mishap(Empire empire)
    {
        // 皇帝按人认：资质、名字读人物视图；真出了意外，有实体的照旧，没有实体的按族谱身故(见 VirtualGenealogySystem.Kill)
        PersonView emperor = empire.EmperorPerson;
        if (!emperor.Alive) return;
        RulerQualitySystem.Grade grade = RulerQualitySystem.Of(emperor);
        string tour = empire.data.tour_kind;
        float chance = MishapBase;
        if (grade is RulerQualitySystem.Grade.Tyrant or RulerQualitySystem.Grade.Dissolute) chance += MishapVice;
        if (tour == EmperorTourSystem.Campaign) chance += MishapCampaign;
        else if (!string.IsNullOrEmpty(tour)) chance += MishapTour;
        if (UnityEngine.Random.value >= chance) return;
        var causes = new List<(string key, float weight)> { ("fall", 1f), ("drown", 0.6f), ("illness", 1.2f), ("assassin", 0.5f), ("lightning", 0.15f) };
        if (grade == RulerQualitySystem.Grade.Tyrant) causes.Add(("assassin", 3f));
        if (grade == RulerQualitySystem.Grade.Dissolute) causes.AddRange(new[] { ("elixir", 2f), ("excess", 2f) });
        if (tour == EmperorTourSystem.Campaign) causes.Add(("arrow", 4f));
        float roll = UnityEngine.Random.value * causes.Sum(cause => cause.weight);
        string key = causes[causes.Count - 1].key;
        foreach ((string cause, float weight) in causes)
        {
            if (roll < weight) { key = cause; break; }
            roll -= weight;
        }
        Kingdom core = empire.CoreKingdom;
        PersonView heir = core.GetHeirPerson();
        bool designated = core.HasDesignatedHeir();
        string text = string.Format(LM.Get("emperor_mishap_" + key), emperor.Name);
        empire.RecordHistory(directContent: text, actorId: emperor.Id);
        TranslateHelper.LogEventMessage(text, core);
        if (emperor.Body != null) BiographySystem.Kill(emperor.Body, LM.Get("death_cause_mishap_" + key));
        else if (KinRoster.Virtual(emperor.Identity)) VirtualGenealogySystem.Kill(emperor.Identity, LM.Get("death_cause_mishap_" + key), false, default);
        Turmoil(empire, heir, designated);
    }

    // 骤然驾崩后的动荡：新君年幼、没有册立储君、无人可继时更重。储君按人认(没有实体的虚拟储君也算有储君，岁数看族谱)
    public static void Turmoil(Empire empire, PersonView heir, bool designated)
    {
        if (empire?.data == null) return;
        float severity = 1f;
        var notes = new List<string>();
        if (!heir.Alive)
        {
            severity *= 1.3f;
            notes.Add("emperor_turmoil_no_heir");
        }
        else if (!heir.Adult)
        {
            severity *= 1.5f;
            notes.Add("emperor_turmoil_child");
        }
        if (!designated)
        {
            severity *= 1.4f;
            notes.Add("emperor_turmoil_undesignated");
        }
        empire.AddMandate(-Mathf.RoundToInt(4f * severity));
        Kingdom core = empire.CoreKingdom;
        foreach (City city in core?.cities?.ToList() ?? new List<City>())
        {
            CityStabilityData state = city?.data == null ? null : CityStabilitySystem.State(city);
            if (state != null) state.stability = Mathf.Max(0f, state.stability - 8f * severity);
        }
        empire.data.powerful_minister_progress += Mathf.RoundToInt(3f * severity);
        string text = LM.Get("emperor_turmoil_history") + string.Concat(notes.Select(LM.Get));
        empire.RecordHistory(directContent: text);
        if (!designated) PrinceStruggleSystem.QueueContest(empire, severity);
    }

    #endregion

    #region 诸王就藩

    // 成年：同虚拟族人的口径(族谱十六岁，见 KinRoster.AdultAge)；原版 isAdult 按亚种的成年年龄，与族谱对不上
    private static bool Grown(Actor actor) => actor.isAdult() || actor.getAge() >= KinRoster.AdultAge;

    private static void Enfeoff(Kingdom kingdom)
    {
        // 君主按人认(君主改纯数据后多半没有实体，见 KingdomRulers)：地图上的皇子要君主有实体才数得出(原版亲子关系挂在实体上)，
        // 族谱里的皇子照君主的族谱身份数，君主没有实体也照常就藩
        PersonView ruler = kingdom.RulerPerson();
        Actor king = ruler.Body;
        City capital = kingdom?.capital;
        if (!ruler.Exists || capital?.data == null || kingdom.cities == null || kingdom.cities.Count < 2) return;
        Actor heir = kingdom.HasHeir() ? kingdom.GetHeir() : null;
        var princes = king?.data == null ? new List<Actor>() : (king.getChildren(false) ?? Enumerable.Empty<Actor>())
            .Where(son => son?.data != null && !son.isRekt() && son.isAlive() && Grown(son) && son != heir &&
                          !son.IsRulerPerson() && !son.IsOnOffice() && son.kingdom == kingdom && son.city == capital).ToList();
        foreach (Actor prince in princes)
        {
            City fief = Fief(prince, kingdom) ?? kingdom.cities
                .Where(city => city?.data != null && !city.isRekt() && city != capital && city.getTile() != null)
                .OrderBy(city => city.units?.Count(unit => unit != null && unit.isAlive() && unit.getParents().Contains(king)) ?? 0)
                .ThenByDescending(CityPopulationSystem.GetBackgroundTotal).FirstOrDefault();
            if (fief == null) continue;
            prince.joinCity(fief);
            if (PureMapMode.Enabled) prince.setCurrentTilePosition(fief.getTile());
            else prince.goTo(fief.getTile());
        }
        // 虚拟族人里的成年皇子(纯净地图下多是这样，以前一直记在京城)：族谱上改记到封地，不落成。
        // 封地同上：有爵位封地的(族谱上看不出，留给落成后再走上面那步)以外，挑皇子最少、人口最多的城
        // 储君按人认(立储不落成，没有实体的也是储君)，不就藩
        long heirIdentity = kingdom.GetHeirPerson().Identity?.id ?? -1L;
        List<PersonalClanIdentity> royalChildren = RulerPersonText.Children(ruler);
        List<PersonalClanIdentity> virtualPrinces = royalChildren
            .Where(son => KinRoster.Virtual(son) && son.age >= KinRoster.AdultAge && son.id != heirIdentity &&
                          KinRoster.CityOf(son) == capital).ToList();
        if (virtualPrinces.Count == 0) return;
        var placed = new Dictionary<long, int>();
        foreach (PersonalClanIdentity son in royalChildren)
        {
            City at = KinRoster.CityOf(son);
            if (at?.data != null) placed[at.data.id] = placed.TryGetValue(at.data.id, out int n) ? n + 1 : 1;
        }
        foreach (PersonalClanIdentity son in virtualPrinces)
        {
            City fief = kingdom.cities.Where(city => city?.data != null && !city.isRekt() && city != capital)
                .OrderBy(city => placed.TryGetValue(city.data.id, out int n) ? n : 0)
                .ThenByDescending(CityPopulationSystem.GetBackgroundTotal).FirstOrDefault();
            if (fief == null) return;
            son.virtual_city_id = fief.data.id;
            placed[fief.data.id] = placed.TryGetValue(fief.data.id, out int count) ? count + 1 : 1;
        }
    }

    // 封地：有实封或虚封的爵位，取那块封地的治所(还在本国的)
    private static City Fief(Actor prince, Kingdom kingdom)
    {
        var data = prince.GetOrCreate();
        IEnumerable<long> titles = (prince.GetOwnedTitle() ?? new List<long>()).ToList();
        if (data.virtual_enfeoff) titles = titles.Append(data.virtual_enfeoff_title_id);
        foreach (long id in titles)
        {
            City seat = ModClass.KINGDOM_TITLE_MANAGER?.get(id)?.title_capital;
            if (seat?.data != null && !seat.isRekt() && seat.kingdom == kingdom && seat != kingdom.capital) return seat;
        }
        return null;
    }

    #endregion
}
