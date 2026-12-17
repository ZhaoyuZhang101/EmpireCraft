using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// Read the current laws at death checks: toggling never changes native stats or
// leaves an age-related death mark/risk behind after the law is disabled.
public static class RealisticAgeSystem
{
    public static bool Enabled => EmpireCraftWorldLawLibrary.empirecraft_law_realistic_age?.isEnabled() == true;
    public static bool OldAgeEnabled => WorldLawLibrary.world_law_old_age?.isEnabled() == true;

    // 开着真实年龄时老死全归年度检查(RoyalHouseSystem.OnBirthday → AgeDeathDue)，原版空闲时的老死检查不再跑：
    // 它查得频繁，超龄错开(见 Due)每查一次掷一次就错不开了
    public static bool CheckNaturalDeath(Actor actor, ref bool result)
    {
        if (!Enabled || actor?.data == null || !actor.isSapient() ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(actor)) return true;
        result = false;
        return false;
    }

    #region 天年随科技时代

    // 用户 2026-10-27(截图：真实年龄开着，可汗 129 岁、在位 94 年，储君 83 岁)："明明开了真实年龄还是死的这么慢，
    // 而且这可是古代，年龄应该随着科技增长"。
    // 那张图把原版"老死"世界法则关了，以前真实年龄跟着它不老死(整张图最老的一百七十多岁)；现在开着真实年龄就自管老死，
    // 不再看原版老死法则，想不老死关掉真实年龄或给不朽特质。
    // 天年(老死的年纪)按本人文化的科技时代(TechTree.json 的 tier，见 TechnologySystem.GetEraTier)定平均，
    // 按人散列上下浮动(近似正态，标准差 LifespanSd)：古代大多死在四十到六十几岁、极少过八十五，逐代延长到近现代；
    // 君主、储君在这之上按资质加减(见 RoyalHouseSystem.RoyalMeanDeathAge)。没开科技树、文化还没用上科技树的按 NoTechMean。
    // 实体与虚拟族人同一个散列(有族谱身份的按身份，落成、并回不变)，科技进步了天年跟着变长
    public const float LifespanSd = 10f;
    // 下标是时代 tier：0 还没研究出技术(同石器)、1 石器、2 铜器、3 青铜、4 铁器、5 中世纪、6 火药、7 工业、8 电气、9 现代、10 原子、11 未来
    private static readonly float[] EraMean = { 46f, 46f, 48f, 50f, 53f, 55f, 58f, 62f, 67f, 72f, 76f, 80f };
    private const float NoTechMean = 54f;
    private const int DeathAgeFloor = 30, DeathAgeCap = 100;

    public static float MeanDeathAge(string culture)
    {
        int tier = EraTier(culture);
        return tier < 0 ? NoTechMean : EraMean[Math.Min(tier, EraMean.Length - 1)];
    }

    public static float MeanDeathAge(Actor actor) => MeanDeathAge(CultureOf(actor));

    public static int MaxDeathAge(float mean) => Math.Min(DeathAgeCap, (int)Math.Round(mean + 3f * LifespanSd));
    private static int MinDeathAge(float mean) => Math.Max(DeathAgeFloor, (int)Math.Round(mean - 2.5f * LifespanSd));

    public static int NaturalDeathAge(long seed, float mean) =>
        Math.Max(MinDeathAge(mean), Math.Min(MaxDeathAge(mean), (int)Math.Round(mean + LifespanSd * PersonZ(seed))));

    // 有族谱身份的按身份(实体与虚拟族人是同一个人，落成后单位编号会换)，没有的按单位
    public static long Seed(Actor actor) => actor.GetPersonalIdentity()?.id ?? actor.id;

    // 按人散列出近似标准正态的数(四个均匀数相加，±3.46)：同一人每次都一样，不会每年重掷
    private static float PersonZ(long seed)
    {
        double sum = 0d;
        ulong x = (ulong)seed * 0x9E3779B97F4A7C15UL + 0x632BE59BD9B4E019UL;
        for (int i = 0; i < 4; i++) sum += Unit(x + (ulong)i * 0xD1B54A32D192ED03UL);
        return (float)((sum - 2d) * 1.7320508d);
    }

    // 本人文化用上了科技树按本人文化(改朝换代、被征服不跟着变)，否则按所在国、所在城
    private static string CultureOf(Actor actor)
    {
        string own = CultureService.GetActorCulture(actor);
        return TechnologySystem.IsActiveFor(own) ? own : TechnologySystem.GetCultureOf(actor);
    }

    private static string CultureOf(PersonalClanIdentity person)
    {
        if (TechnologySystem.IsActiveFor(person.culture)) return person.culture;
        return person.virtual_city_id < 0 ? "" : TechnologySystem.GetCultureOf(World.world?.cities?.get(person.virtual_city_id));
    }

    // 每个文化的时代一年算一次(GetEraTier 要过一遍已研究的技术)；-1 没开科技树或这个文化还没用上
    private static readonly Dictionary<string, (int year, int tier)> EraCache = new(StringComparer.Ordinal);
    private static object _eraWorld;

    private static int EraTier(string culture)
    {
        if (string.IsNullOrEmpty(culture) || !TechnologySystem.IsActiveFor(culture)) return -1;
        if (!ReferenceEquals(_eraWorld, World.world))
        {
            _eraWorld = World.world;
            EraCache.Clear();
        }
        int year = World.world == null ? 0 : Date.getCurrentYear();
        if (EraCache.TryGetValue(culture, out (int year, int tier) cached) && cached.year == year) return cached.tier;
        int tier = Math.Max(0, TechnologySystem.GetEraTier(culture));
        EraCache[culture] = (year, tier);
        return tier;
    }

    // 每年过生日查一次(RoyalHouseSystem.OnBirthday)：到了天年就寿终(实体与族谱人同一套判定，见 DeathDue)
    public static bool AgeDeathDue(Actor actor) => DeathDue(PersonView.Of(actor));

    #region 老死判定：实体与族谱人同一套

    // 2026-12-02 朝堂人物纯数据化 7.3(人物身故统一)：以前实体与族谱人各判各的——族谱人没有储君锚定(并回人口时锚定丢了)、
    // 剧本保底不分是不是还在储位，关着真实年龄时每年至多死九成(实体三成五)。现在实体过生日(RoyalHouseSystem.OnBirthday)
    // 与族谱年度身故队列(VirtualGenealogySystem，经 IsVirtualAgeDeathDue)都走这一个判定：
    //   · 不朽(实体的特质；族谱人记下的不朽)不老死；
    //   · 真实年龄开着：穿越元老按席位的天年；君主、储君按锚定(RoyalLifespan：成为君主储君时的年纪、即位保底、剧本开局保底，
    //     记在族谱身份上，并回人口、落成都跟人走；族谱人只会是储君)；其余按科技时代的天年；
    //   · 关着：原版老死法则开着时按原版寿命曲线掷，每个世界年至多 NativeYearlyCap(实体只在纯净地图、无小人模式每年生日掷一次，
    //     有小人时原版自己查；族谱人一轮身故检查跨了几年的按年数复合，见 NativeDue)。
    // 元老天年只认地图上的元老：元老并回人口后席位回到名册、由席位自己按天年传给子女(见 TransmigrantSystem.Yearly)，族谱人连不上席位
    public static bool DeathDue(PersonView person)
    {
        if (!person.Alive) return false;
        Actor body = person.Body;
        PersonalClanIdentity identity = person.Identity;
        if (body == null && (identity == null || !identity.is_alive)) return false;
        if (body != null ? !body.isSapient() || body.hasTrait("immortal") : identity.virtual_immortal) return false;
        if (Enabled)
        {
            EnsureAnchorWorld();
            int age = person.Age;
            // 穿越政权的元老按席位的天年(现代人的寿数，见 TransmigrantSystem.SenatorDeathAge)
            if (body != null && TransmigrantSystem.SenatorDeathAge(body, out int senatorAge)) return Due(age, senatorAge);
            long realm = RoyalRealm(person);
            if (realm != NotRoyal)
                // 记不下锚定的(既没有族谱身份也没有实体，实际碰不到)按本来的天年，同常人留宽限
                return TryRoyalLifespan(person, realm, out int lifespan) ? age >= lifespan : Due(age, RoyalNatural(person));
            // 这一回不在君位储位：记下中断过，再立时按那时的年纪重新锚定(先前许下的保底还在将来的不收回，见 Anchor)
            if (identity != null && identity.royal_anchor_realm != NotRoyal) identity.royal_anchor_realm = NotRoyal;
            return Due(age, NaturalDeathAge(Seed(person), MeanDeathAge(person)));
        }
        if (!OldAgeEnabled) return false;
        if (body != null)
        {
            if (!CityPopulationSystem.AbstractPopulationEnabled && !PureMapMode.Enabled) return false;
            return Math.Min(NativeYearlyCap, NativeDeathChance(body.getAge(), body.stats?["lifespan"] ?? 0f)) > UnityEngine.Random.value;
        }
        return NativeDue(identity);
    }

    // 有族谱身份的按身份(实体与族谱人是同一个人)，没有的按单位
    public static long Seed(PersonView person) => person.Identity?.id ?? person.Body?.id ?? person.Id;

    public static float MeanDeathAge(PersonView person) =>
        person.Body != null ? MeanDeathAge(person.Body) : person.Identity != null ? MeanDeathAge(CultureOf(person.Identity)) : NoTechMean;

    // 不在君位储位
    private const long NotRoyal = -1L;
    // 剧本开局记下、还没查过：头一回查到在君位储位就算接着(开局时储君可能还没登记到国上)
    private const long ScenarioRealm = -2L;

    // 君主、储君：实体照 RoyalHouseSystem.IsRoyal；族谱人看是不是哪国的君主(见 KingdomRulers)、储君(立储不落成，见 KingdomExtension.GetHeirPerson)
    public static bool IsRoyal(PersonView person) => RoyalRealm(person) != NotRoyal;

    // 在哪一国的君位储位(锚定按国认接没接着)：实体是所在国(RoyalHouseSystem.IsRoyal 认的就是所在国的君主、储君)，族谱人是立他为储的国；
    // 不在君位储位为 NotRoyal
    private static long RoyalRealm(PersonView person)
    {
        if (person.Body != null) return RoyalHouseSystem.IsRoyal(person.Body) ? person.Body.kingdom?.id ?? 0L : NotRoyal;
        // 没有实体的君主(纯净地图，国官职的任上者)也在君位：即位时许下的保底才作数，不然老臣称帝当年就寿终
        return KingdomRulers.RealmOf(person)?.id ?? HeirKingdomOf(person.Identity)?.id ?? NotRoyal;
    }

    // 族谱人是哪国的储君(不是为空)。储君记在国家的扩展数据里(heir_identity)，按族谱身份反查：索引每帧、或立储改储后(OnHeirChanged)
    // 重建一次(族谱年度身故队列一帧查上千人，不能每人把各国翻一遍；按帧不按世界时间，暂停时世界时间不走也照样跟上)，命中的再按 IsHeir 复核。
    // 索引里没有、而上回查到时在储位(或剧本开局记下、保底还没到)的人逐国慢查一遍兜底：同一帧里刚立、刚改的储君不至于被当成平民、断了锚定
    private static readonly Dictionary<long, Kingdom> HeirIndex = new();
    private static int _heirIndexFrame = -1, _heirIndexVersion = -1, _heirVersion;
    private static object _heirIndexToken;

    // 立储、改储、撤储后调(KingdomExtension.SetHeir、RemoveHeir 等写 heir_identity 的地方)：储君索引作废
    public static void OnHeirChanged() => _heirVersion++;

    public static Kingdom HeirKingdomOf(PersonalClanIdentity person)
    {
        if (person == null || !person.is_alive || World.world?.kingdoms == null) return null;
        int frame = UnityEngine.Time.frameCount;
        // 读档时世界对象不换，帝国管理器换新的(见 SaveManagerPatch.ClearPersistentWorldState)：拿它认是不是换了世界
        if (!ReferenceEquals(_heirIndexToken, ModClass.EMPIRE_MANAGER) || frame != _heirIndexFrame || _heirVersion != _heirIndexVersion)
        {
            _heirIndexToken = ModClass.EMPIRE_MANAGER;
            _heirIndexFrame = frame;
            _heirIndexVersion = _heirVersion;
            HeirIndex.Clear();
            foreach (Kingdom kingdom in World.world.kingdoms)
            {
                if (!LiveKingdom(kingdom)) continue;
                long heir = kingdom.GetOrCreate().heir_identity;
                if (heir > 0) HeirIndex[heir] = kingdom;
            }
        }
        if (HeirIndex.TryGetValue(person.id, out Kingdom found) && LiveKingdom(found) && found.IsHeir(person)) return found;
        bool scenario = person.royal_scenario_floor >= 0 && person.age < person.royal_scenario_floor;
        if (person.royal_anchor_realm == NotRoyal && !scenario) return null;
        foreach (Kingdom kingdom in World.world.kingdoms)
            if (LiveKingdom(kingdom) && kingdom.IsHeir(person)) return kingdom;
        return null;
    }

    private static bool LiveKingdom(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;

    #endregion

    // 过了天年 OverdueGraceYears 年以上的(法则刚接管、读旧档、换了文化、科技失传)每年 OverdueChance，
    // 几年里错开，不在同一年成批寿终(君主、储君另有保底，见 RoyalLifespan)
    // 过了天年 OverdueCertainYears 年以上的不再错开，当年寿终：以前虚拟族人的身故检查常被族谱瘦身挤掉(见
    // VirtualGenealogySystem.Tick)，旧档里攒下一两百岁的人，每回只死三成五，又拖好些年
    private const int OverdueGraceYears = 1, OverdueCertainYears = 10;
    private const float OverdueChance = 0.35f;

    private static bool Due(int age, int deathAge) =>
        age >= deathAge && (age - deathAge <= OverdueGraceYears || age - deathAge > OverdueCertainYears ||
                            UnityEngine.Random.value < OverdueChance);

    // 族谱人本来的天年(同实体一个散列，不看君位储位的锚定)
    public static int NaturalDeathAge(PersonalClanIdentity person) => NaturalDeathAge(person.id, MeanDeathAge(CultureOf(person)));

    // 早该寿终、族谱还没结到他的人(只看没有实体的：地图上的人每年生日都查)。选君、立储、迎立、封王不挑这样的人——
    // 2026-12-17 盛唐那局族谱年结越拖越久(见 FrameGrantRules.LineagePace)，一万七千多在世的族谱人里六千多过了九十，
    // 各条择立的路子多半年长在先，专把这些人挑出来，每即位一次又照 AccessionMinYears 续寿，
    // 好几国的君主一百多岁即位(日本的"清"151 岁又被迎立一回，174 岁还在位)。
    //   · 在君位储位的照锚定(做储君、即位时许下的天年)，没锚定过的多给 OverdueCertainYears 年；许下的保底还在将来的不算；
    //   · 关着真实年龄的，原版曲线已到每年封顶(NativeYearlyCap)才算
    public static bool Overdue(PersonalClanIdentity person)
    {
        if (person == null || !person.is_alive || !person.is_virtual || person.virtual_immortal) return false;
        if (!Enabled) return OldAgeEnabled && NativeYearly(person) >= NativeYearlyCap;
        int age = person.age, natural = NaturalDeathAge(person);
        if (age <= natural + OverdueGraceYears || age <= FloorOf(person)) return false;
        if (!IsRoyal(PersonView.Of(person))) return true;
        return person.royal_anchor_age < 0
            ? age > natural + OverdueCertainYears
            : age > Settle(person.id, MeanDeathAge(CultureOf(person)), natural, person.royal_anchor_age, FloorOf(person)) + OverdueGraceYears;
    }

    #endregion

    // 生养子女的最低年纪(用户 2026-10-26 "会出现儿子比父亲大，以及3岁就有儿子")：原版几岁就算成年，模组的生育入口
    // (原版怀孕判定的替换、妻妾添丁、君主无子强制生育、司生育的女官)以前只看成年，几岁的人也生养。
    // 智慧种族十六岁起：开着真实年龄一律按人类；关着按物种寿命折算(同 CityPopulationSystem.AssignAdultAge)
    public const int ParentAge = 16;

    public static int MinParentAge(Actor actor)
    {
        if (actor?.data == null || !actor.isSapient()) return 0;
        if (Enabled) return ParentAge;
        float lifespan = actor.stats?["lifespan"] ?? 0f;
        return lifespan > 0f && lifespan < 80f ? Math.Max(1, (int)Math.Round(ParentAge * lifespan / 80f)) : ParentAge;
    }

    // 没有这个人(单亲生育、对方空着)算够
    public static bool OldEnoughToParent(Actor actor) => actor?.data == null || actor.getAge() >= MinParentAge(actor);

    // 生养的最高年纪：母亲不过 MotherAgeMax、父亲不过 FatherAgeMax(同 RoyalHouseSystem 宗室添丁)；关着真实年龄时按物种寿命折算。
    // 君主无子强制生育、司生育的女官以前只看下限，六七十岁照样生
    public const int MotherAgeMax = 45, FatherAgeMax = 60;

    public static bool YoungEnoughToParent(Actor actor)
    {
        if (actor?.data == null || !actor.isSapient()) return true;
        int max = actor.data.sex == ActorSex.Female ? MotherAgeMax : FatherAgeMax;
        float lifespan = actor.stats?["lifespan"] ?? 0f;
        if (!Enabled && lifespan > 0f) max = Math.Max(MinParentAge(actor) + 1, (int)Math.Round(max * lifespan / 80f));
        return actor.getAge() <= max;
    }

    // 君主未成年(亲政的年纪同生养，见 MinParentAge)。原版 isAdult 按亚种的成年年龄，几岁就算成年：七岁的皇帝没人辅政、
    // 亲征当统帅、战功全记在自己头上(用户 2026-10-27 转玩家截图"幼儿即位应权臣太后主政""威权也应该涨权臣的")
    public static bool IsMinor(Actor actor) => actor?.data != null && (!actor.isAdult() || actor.getAge() < MinParentAge(actor));

    #region 宗室天年：成为君主、储君时的年纪

    // 用户 2026-10-21 转群友："加了真实年龄后，经常一称帝没有一年就死，要不就是依旧活这么久"。
    // 君主、储君的天年(平均五十二)比常人(六十到八十)短，而天年只看此刻是不是君主：六十多岁的大臣、宿将、
    // 开国补记的长子(见 VirtualGenealogySystem.EnsureFounderHouse)被立为君主、储君，天年当场从常人的七十上下
    // 掉到宗室的五十上下，已经过了，下一个年头就寿终——原版选君偏爱年长望重的人，无小人模式落成的官员二十五到五十五岁、
    // 又活到六七十，称王称帝时多半已过五十(日志里开国之君 57、67、74、80、84、101 岁)。
    // 现在记下成为君主、储君时的年纪(锚定，记在族谱身份上 PersonalClanIdentity.royal_anchor_*；没有族谱身份的实体记在扩展数据里)：
    //   · 本来的天年(RoyalDeathAge)在保底之后的照旧；
    //   · 本来的天年已到或保底之前就到的，按"活到这个年纪的人还能活多久"另取一个(SurvivorDeathAge：同一正态分布截去
    //     锚定年纪以下的部分，按人取数)——六十岁即位余寿中位七年、七十岁五年、八十岁以上三四年，接近古人的余寿；
    //   · 即位(KingdomPatch 的 setKing 补丁，见 OnCrowned)后至少 AccessionMinYears 年不寿终：
    //     资质后来定为荒淫之君(天年减十)也不至于登基当年就死；意外、暴病照旧(见 RoyalHouseSystem.Mishap)；
    //   · 没有即位那一下的(储君、旧档里在位的君主、真实年龄刚打开)：头一回年度检查时补定，保底 1~5 年按人错开，
    //     旧档里已经超龄的君主不会一读档就成批寿终；
    //   · 上回查老死时不在这一国的君位储位(中间不在位过、换了国)又再立的，按再立时的年纪重新锚定，先前许下的保底还在将来的不收回
    //     (2026-12-02 以前按一年半没看到在位判中断：没有实体的储君只在族谱年度身故队列里查，一轮常超过一年半，每回都当中断重锚、
    //     保底一再往后推、老死不了，剧本开局保底也被换成一到五年；现在按国认，查老死时不在位就记下中断，见 DeathDue)；
    //   · 剧本开局保底另记一份(royal_scenario_floor)，还在君位储位就照它(同以前没有实体的储君的开局保底)。
    // 2026-10-27 起君主、储君与常人同按科技时代定天年(见上)，只差资质加减；锚定照旧管资质减寿、超龄的人被立、
    // 旧档里在位的超龄君主(原版老死关着时没查过的)。
    // 非人类物种、长寿亚种开着真实年龄时一样按这套天年(法则说明："智慧种族按科技时代定天年")；不朽特质照旧不老死
    public const int AccessionMinYears = 3;
    private const int LateMinYears = 1, LateSpreadYears = 5;
    // 没有族谱身份的实体(锚定记在扩展数据里)：一年 60 秒，一年半没看到在位就算中断过(生日每年都查，按时间判得准)
    private const double RoyalGapSeconds = 90d;
    // 取样上限：截尾正态的极端尾巴不取(至多到本时代的天年上限 MaxDeathAge，或锚定后再 15 年)
    private const int SurvivorMaxYears = 15;

    public static int RoyalLifespan(Actor actor) => RoyalLifespan(PersonView.Of(actor));

    // 按人(实体与没有实体的储君同一套)
    public static int RoyalLifespan(PersonView person) =>
        TryRoyalLifespan(person, RoyalRealm(person), out int lifespan) ? lifespan : RoyalNatural(person);

    // realm：此刻在哪一国的君位储位(见 RoyalRealm)。记不下锚定的(既没有族谱身份也没有实体)返回 false
    private static bool TryRoyalLifespan(PersonView person, long realm, out int lifespan)
    {
        lifespan = 0;
        int natural = RoyalNatural(person);
        PersonalClanIdentity identity = person.Identity;
        if (identity != null)
        {
            AdoptLegacyAnchor(person, identity);
            // 头一回，或上回查到时不在这一国的君位储位(中间不在位过、换了国)：按此刻的年纪重新锚定
            if (identity.royal_anchor_age < 0 || identity.royal_anchor_realm != realm && identity.royal_anchor_realm != ScenarioRealm)
                Anchor(person, false, realm);
            identity.royal_anchor_realm = realm;
            lifespan = Settle(Seed(person), RoyalMean(person), natural, identity.royal_anchor_age, FloorOf(identity));
            return true;
        }
        // 没有族谱身份的实体：记在实体的扩展数据里，按上回看到在位的时间判中断
        ActorExtension.ActorExtraData data = person.Body?.GetOrCreate();
        if (data == null) return false;
        double now = World.world?.getCurWorldTime() ?? 0d;
        if (data.royal_anchor_age < 0 || data.royal_seen_at < 0d || now - data.royal_seen_at > RoyalGapSeconds)
            Anchor(person, false, realm);
        data.royal_seen_at = now;
        lifespan = Settle(Seed(person), RoyalMean(person), natural, data.royal_anchor_age, data.royal_anchor_floor);
        return true;
    }

    private static int Settle(long seed, float royalMean, int natural, int anchor, int floor)
    {
        if (anchor < 0 || natural >= floor) return natural;
        return Math.Max(floor, SurvivorDeathAge(seed, royalMean, anchor));
    }

    // 保底到几岁：锚定的保底与剧本开局保底取大
    private static int FloorOf(PersonalClanIdentity identity) => Math.Max(identity.royal_anchor_floor, identity.royal_scenario_floor);

    // 君主、储君本来的天年与平均天年：实体照 RoyalHouseSystem(君主按资质加减)；族谱人只会是储君，同常人
    private static int RoyalNatural(PersonView person) =>
        person.Body != null ? RoyalHouseSystem.RoyalDeathAge(person.Body) : NaturalDeathAge(Seed(person), MeanDeathAge(person));

    private static float RoyalMean(PersonView person) =>
        person.Body != null ? RoyalHouseSystem.RoyalMeanDeathAge(person.Body) : MeanDeathAge(person);

    // 新君即位(KingdomPatch.new_emperor，读档不算)：按即位时的年纪锚定(储君即位：做储君时许下的保底还在将来的不收回)
    public static void OnCrowned(Actor actor)
    {
        if (!Enabled || actor?.data == null || !actor.isAlive() || !actor.isSapient() || actor.hasTrait("immortal")) return;
        EnsureAnchorWorld();
        Anchor(PersonView.Of(actor), true, actor.kingdom?.id ?? 0L);
    }

    // 剧本开局的君主、储君(用户 2026-11-04 转玩家"一开局皇帝就死了")：剧本写的年纪多半已近天年，只有即位保底 AccessionMinYears，
    // 开局第三年成批寿终(日志里吐蕃、帕拉、甲斐、粟特罗兹同一年没)。开局保底 ScenarioMinYears 年起、按人错开 ScenarioSpreadYears 年；
    // 过了保底照常按 Settle 定天年，也不是人人只活到保底
    private const int ScenarioMinYears = 10, ScenarioSpreadYears = 8;

    public static void OnScenarioStart(Actor actor)
    {
        if (!Enabled || actor?.data == null || !actor.isAlive() || !actor.isSapient() || actor.hasTrait("immortal")) return;
        EnsureAnchorWorld();
        int age = actor.getAge();
        int floor = ScenarioFloor(Seed(actor), age);
        PersonalClanIdentity identity = actor.GetPersonalIdentity();
        if (identity != null)
        {
            ScenarioAnchor(identity, age, floor);
            return;
        }
        var data = actor.GetOrCreate();
        data.royal_anchor_age = age;
        data.royal_anchor_floor = floor;
        data.royal_seen_at = World.world?.getCurWorldTime() ?? 0d;
    }

    // 剧本开局记成族谱人的储君(没有实体，见 WorldMapScenario.RecordKin)：同实体一样的开局保底(散列种子同实体，按族谱身份)，
    // 记在族谱身份上(不为它建扩展数据)；还在储位时寿终检查照它(见 DeathDue、RoyalLifespan)，即位落成后按即位重新锚定时保底不收回
    public static void OnScenarioStart(PersonalClanIdentity person)
    {
        if (!Enabled || person == null || !person.is_alive || !person.is_virtual || person.virtual_immortal) return;
        EnsureAnchorWorld();
        int age = person.age;
        ScenarioAnchor(person, age, ScenarioFloor(person.id, age));
    }

    private static int ScenarioFloor(long seed, int age) =>
        age + ScenarioMinYears + (int)(Unit((ulong)seed * 0x9FB21C651E98DF25UL + 0x165667B19E3779F9UL) * ScenarioSpreadYears);

    private static void ScenarioAnchor(PersonalClanIdentity identity, int age, int floor)
    {
        identity.royal_anchor_age = age;
        identity.royal_anchor_floor = floor;
        identity.royal_anchor_realm = ScenarioRealm;
        identity.royal_scenario_floor = floor;
    }

    // realm：此刻在哪一国的君位储位(即位时是即位的国)
    private static void Anchor(PersonView person, bool crowned, long realm)
    {
        int age = person.Age;
        int years = crowned
            ? AccessionMinYears
            : LateMinYears + (int)(Unit((ulong)Seed(person) * 0x9FB21C651E98DF25UL + 0xD1B54A32D192ED03UL) * LateSpreadYears);
        int floor = age + years;
        PersonalClanIdentity identity = person.Identity;
        if (identity != null)
        {
            AdoptLegacyAnchor(person, identity);
            // 储君即位、中断过又再立：先前许下的保底还在将来的不收回
            if (identity.royal_anchor_age >= 0 && identity.royal_anchor_floor > age) floor = Math.Max(floor, identity.royal_anchor_floor);
            identity.royal_anchor_age = age;
            identity.royal_anchor_floor = floor;
            identity.royal_anchor_realm = realm;
            floor = FloorOf(identity);
        }
        else
        {
            ActorExtension.ActorExtraData data = person.Body?.GetOrCreate();
            if (data == null) return;
            if (data.royal_anchor_age >= 0 && data.royal_anchor_floor > age) floor = Math.Max(floor, data.royal_anchor_floor);
            data.royal_anchor_age = age;
            data.royal_anchor_floor = floor;
            data.royal_seen_at = World.world?.getCurWorldTime() ?? 0d;
        }
        int natural = RoyalNatural(person);
        // 本来的天年够用的不记(每年即位的君主很多)；只记要另定的
        if (natural >= floor) return;
        int settled = Settle(Seed(person), RoyalMean(person), natural, age, floor);
        Log($"{(crowned ? "即位" : "补定")} {Who(person)} {age} 岁，本来天年 {natural}，" +
            $"另定 {settled}(余寿 {settled - age} 年，至少到 {floor})");
    }

    #region 旧档锚定搬到族谱身份上

    // 2026-12-02 以前锚定记在扩展数据里(ActorExtraData.royal_anchor_*)：有族谱身份的搬到族谱身份上，扩展数据里的清掉；
    // 没有实体的人那条扩展数据只剩编号的(当年为记剧本开局保底建的)一并删掉(见 PersonExtras.RemoveIfBlank)。
    // 读档后头一回用到时整体搬一遍(EnsureAnchorWorld)，查到某人时再补一次(AdoptLegacyAnchor)
    private static object _anchorWorld;

    private static void EnsureAnchorWorld()
    {
        if (ReferenceEquals(_anchorWorld, ModClass.EMPIRE_MANAGER) || World.world == null) return;
        // 族谱、扩展数据还没载入完：下回再搬
        if (SpecificClanManager._globalPersonLookup.Count == 0 || PersonExtras.Count == 0) return;
        _anchorWorld = ModClass.EMPIRE_MANAGER;
        foreach (long id in PersonExtras.AnchoredIds())
        {
            ActorExtension.ActorExtraData data = PersonExtras.Get(id);
            if (data == null || data.royal_anchor_age < 0) continue;
            Actor actor = World.world.units?.get(id);
            if (actor?.data != null && !actor.isRekt() && actor.isAlive())
            {
                // 没有族谱身份的实体照旧记在扩展数据里
                PersonalClanIdentity own = actor.GetPersonalIdentity();
                if (own != null) MoveLegacyAnchor(id, data, own, PersonView.Of(actor));
                continue;
            }
            SpecificClanManager._actorToPersonLookup.TryGetValue(id, out PersonalClanIdentity person);
            person ??= SpecificClanManager.PersonByActorId(id);
            if (person == null || !person.is_alive || !person.is_virtual || person.actor_id != id) continue;
            MoveLegacyAnchor(id, data, person, PersonView.Of(person));
        }
    }

    private static void AdoptLegacyAnchor(PersonView person, PersonalClanIdentity identity)
    {
        long id = person.Body?.data?.id ?? identity.actor_id;
        ActorExtension.ActorExtraData data = id > 0 ? PersonExtras.Get(id) : null;
        if (data == null || data.royal_anchor_age < 0) return;
        MoveLegacyAnchor(id, data, identity, person);
    }

    private static void MoveLegacyAnchor(long id, ActorExtension.ActorExtraData data, PersonalClanIdentity identity, PersonView person)
    {
        bool bodiless = person.Body == null;
        if (identity.royal_anchor_age < 0)
        {
            identity.royal_anchor_age = data.royal_anchor_age;
            identity.royal_anchor_floor = data.royal_anchor_floor;
            // 上回看到在位不到一年半的算接着(记下此刻在哪国的君位储位)，否则下回按中断重新锚定(保底还在将来的不收回)
            double now = World.world?.getCurWorldTime() ?? 0d;
            bool recent = data.royal_seen_at >= 0d && now >= data.royal_seen_at && now - data.royal_seen_at <= RoyalGapSeconds;
            identity.royal_anchor_realm = recent ? RoyalRealm(person) : NotRoyal;
            // 以前没有实体的人扩展数据里的锚定只有剧本开局保底一种(旧 OnScenarioStart(族谱人)，在储位就照它)
            if (bodiless) identity.royal_scenario_floor = Math.Max(identity.royal_scenario_floor, data.royal_anchor_floor);
        }
        data.royal_anchor_age = -1;
        data.royal_anchor_floor = -1;
        data.royal_seen_at = -1d;
        if (bodiless) PersonExtras.RemoveIfBlank(id);
    }

    #endregion

    // 活到 anchor 岁的人的天年：正态 N(平均天年, LifespanSd) 截去 anchor 以下，按人(与锚定年纪)取一个上尾概率
    public static int SurvivorDeathAge(Actor actor, int anchor) =>
        SurvivorDeathAge(Seed(actor), RoyalHouseSystem.RoyalMeanDeathAge(actor), anchor);

    public static int SurvivorDeathAge(long seed, float mean, int anchor)
    {
        double sd = LifespanSd;
        double u = Unit((ulong)seed * 0xC2B2AE3D27D4EB4FUL + (ulong)Math.Max(0, anchor) * 0x165667B19E3779F9UL);
        double tail = UpperTail((anchor - mean) / sd);
        // 远远超龄(旧档里一两百岁的人)：上尾小到算不准，一到四年按人错开
        if (tail < 1e-9) return anchor + 1 + (int)(u * 4d);
        double z = -InverseNormal(tail * (1d - u));
        int age = (int)Math.Ceiling(mean + sd * z);
        return Math.Max(anchor, Math.Min(age, Math.Max(MaxDeathAge(mean), anchor + SurvivorMaxYears)));
    }

    // 按人散列成 [0,1) 的数(splitmix64 收尾)
    private static double Unit(ulong x)
    {
        x ^= x >> 30;
        x *= 0xBF58476D1CE4E5B9UL;
        x ^= x >> 27;
        x *= 0x94D049BB133111EBUL;
        x ^= x >> 31;
        return (x >> 11) * (1d / 9007199254740992d);
    }

    // 标准正态的上尾概率 Q(z) = erfc(z/√2)/2(Numerical Recipes 的 erfc 逼近，相对误差 1.2e-7，尾部也准)
    private static double UpperTail(double z)
    {
        double x = z / Math.Sqrt(2d);
        double a = Math.Abs(x);
        double t = 1d / (1d + 0.5d * a);
        double erfc = t * Math.Exp(-a * a - 1.26551223d + t * (1.00002368d + t * (0.37409196d + t * (0.09678418d +
            t * (-0.18628806d + t * (0.27886807d + t * (-1.13520398d + t * (1.48851587d +
            t * (-0.82215223d + t * 0.17087277d)))))))));
        return 0.5d * (x >= 0d ? erfc : 2d - erfc);
    }

    // 标准正态分位数(Acklam 有理逼近，相对误差 1.2e-9)
    private static readonly double[] InvA =
        { -3.969683028665376e+01, 2.209460984245205e+02, -2.759285104469687e+02, 1.383577518672690e+02, -3.066479806614716e+01, 2.506628277459239e+00 };
    private static readonly double[] InvB =
        { -5.447609879822406e+01, 1.615858368580409e+02, -1.556989798598866e+02, 6.680131188771972e+01, -1.328068155288572e+01 };
    private static readonly double[] InvC =
        { -7.784894002430293e-03, -3.223964580411365e-01, -2.400758277161838e+00, -2.549732539343734e+00, 4.374664141464968e+00, 2.938163982698783e+00 };
    private static readonly double[] InvD =
        { 7.784695709041462e-03, 3.224671290700398e-01, 2.445134137142996e+00, 3.754408661907416e+00 };

    private static double InverseNormal(double p)
    {
        if (p <= 0d) return -40d;
        if (p >= 1d) return 40d;
        const double low = 0.02425d;
        if (p < low || p > 1d - low)
        {
            double q = Math.Sqrt(-2d * Math.Log(p < low ? p : 1d - p));
            double x = (((((InvC[0] * q + InvC[1]) * q + InvC[2]) * q + InvC[3]) * q + InvC[4]) * q + InvC[5]) /
                       ((((InvD[0] * q + InvD[1]) * q + InvD[2]) * q + InvD[3]) * q + 1d);
            return p < low ? x : -x;
        }
        double r0 = p - 0.5d, r = r0 * r0;
        return (((((InvA[0] * r + InvA[1]) * r + InvA[2]) * r + InvA[3]) * r + InvA[4]) * r + InvA[5]) * r0 /
               (((((InvB[0] * r + InvB[1]) * r + InvB[2]) * r + InvB[3]) * r + InvB[4]) * r + 1d);
    }

    #endregion

    #region 真实年龄关着时：每年按原版寿命曲线查一次

    // 真实年龄关着时只剩原版的老死检查，原版只在人物空闲时查(Actor.checkNaturalDeath)，纯净地图、无小人模式下几乎查不到：
    // 存档里关着真实年龄的世界，皇帝在位七八十年、一百零二年的都有(实体活到一两百岁)。这两种模式下每年过生日照原版的
    // 曲线(寿命按亚种基因与特质，超过寿命后逐年升高，这里每年至多三成五)掷一次，与虚拟族人一样(见 DeathDue)；
    // 有小人的普通模式原版自己查得到，不另掷。每年至多 NativeYearlyCap(族谱人同一上限，以前是九成)：
    // 旧档里早已活过寿命一大截的不在头一年成批老死
    private const float NativeYearlyCap = 0.35f;

    public static bool NativeAgeDeathDue(Actor actor) => !Enabled && DeathDue(PersonView.Of(actor));

    // 族谱人：族谱年度身故检查一轮可能跨了几年(族谱大、游戏快时)，按距上回掷的年数复合 1-(1-p)^年数(p 每年至多 NativeYearlyCap)，
    // 同实体每年一掷；同一年里再查不再掷。还没过寿命的(p 为 0)不记年份，免得人人存一笔
    private const int NativeCompoundMaxYears = 10;

    // 原版寿命曲线这一年的机会(族谱年结的快照用，见 VirtualGenealogySystem.Year)
    public static float NativeYearly(PersonalClanIdentity identity)
    {
        if (!(identity.virtual_native_lifespan > 0f)) identity.virtual_native_lifespan = SpeciesLifespan(identity.species);
        return Math.Min(NativeYearlyCap, NativeDeathChance(identity.age, identity.virtual_native_lifespan ?? 0f));
    }

    private static bool NativeDue(PersonalClanIdentity identity)
    {
        // 旧存档、虚拟出生的子女没记下寿命：按物种补上。以前读物种资产上的 lifespan，原版寿命其实写在亚种基因里、
        // 物种资产上是 0，按原版 0 即不老死，关了真实年龄时这些虚拟族人活到两三百岁还在议立新君的名单里
        if (!(identity.virtual_native_lifespan > 0f)) identity.virtual_native_lifespan = SpeciesLifespan(identity.species);
        float chance = Math.Min(NativeYearlyCap, NativeDeathChance(identity.age, identity.virtual_native_lifespan ?? 0f));
        if (chance <= 0f) return false;
        int year = World.world == null ? 0 : Date.getCurrentYear();
        int last = identity.native_death_year;
        if (last == year) return false;
        int years = last >= 0 && last < year ? Math.Min(NativeCompoundMaxYears, year - last) : 1;
        identity.native_death_year = year;
        return 1d - Math.Pow(1d - chance, years) > UnityEngine.Random.value;
    }

    #endregion

    #region 诊断([EmpireCraft][寿数]，每年至多 LogsPerYear 条)

    private const int LogsPerYear = 16;
    private static int _logYear = int.MinValue, _logCount;

    private static string Who(Actor actor)
    {
        string realm = actor.kingdom?.data == null ? "" : actor.kingdom.GetKingdomName();
        string role = actor.IsRulerPerson() ? "君主" : "储君";
        return $"{actor.getName()}({realm}{role})";
    }

    // 没有实体的只会是储君
    private static string Who(PersonView person)
    {
        if (person.Body != null) return Who(person.Body);
        Kingdom kingdom = HeirKingdomOf(person.Identity);
        return $"{person.Name}({(kingdom?.data == null ? "" : kingdom.GetKingdomName())}储君，无实体)";
    }

    // 君主、储君老死时记一行：享年、天年怎么定的
    public static void LogRoyalDeath(Actor actor, string source)
    {
        if (actor?.data == null) return;
        int age = actor.getAge();
        if (!Enabled)
        {
            Log($"寿终 {Who(actor)} 享年 {age}，真实年龄关着，按原版寿命 {Math.Round(actor.stats?["lifespan"] ?? 0f)}({source})");
            return;
        }
        int natural = RoyalHouseSystem.RoyalDeathAge(actor);
        PersonalClanIdentity identity = actor.GetPersonalIdentity();
        int anchorAge, floor;
        if (identity != null)
        {
            anchorAge = identity.royal_anchor_age;
            floor = FloorOf(identity);
        }
        else
        {
            var data = actor.GetOrCreate();
            anchorAge = data.royal_anchor_age;
            floor = data.royal_anchor_floor;
        }
        int settled = Settle(Seed(actor), RoyalHouseSystem.RoyalMeanDeathAge(actor), natural, anchorAge, floor);
        string anchor = anchorAge < 0 ? "未锚定" : $"{anchorAge} 岁锚定，保底到 {floor}";
        Log($"寿终 {Who(actor)} 享年 {age}，本来天年 {natural}，定下的天年 {settled}，{anchor}({source})");
    }

    private static void Log(string text)
    {
        try
        {
            int year = World.world == null ? 0 : Date.getCurrentYear();
            if (year != _logYear)
            {
                _logYear = year;
                _logCount = 0;
            }
            if (_logCount++ >= LogsPerYear) return;
            NeoModLoader.services.LogService.LogInfo("[EmpireCraft][寿数] " + text);
        }
        catch
        {
            // 诊断失败不影响生死
        }
    }

    #endregion

    public static void CaptureNativeLifetime(Actor actor, PersonalClanIdentity person)
    {
        person.virtual_native_lifespan = actor.stats?["lifespan"] ?? 0f;
        person.virtual_immortal = actor.hasTrait("immortal");
    }

    // 族谱年度身故队列(VirtualGenealogySystem.CheckDeath)：同实体一个判定(见 DeathDue)——真实年龄开着按科技时代的天年
    // (与实体同一个散列)，储君按锚定与剧本保底；关着照原版寿命曲线，每个世界年至多 NativeYearlyCap(一轮跨几年的复合，见 NativeDue)
    public static bool IsVirtualAgeDeathDue(PersonalClanIdentity person) => person != null && DeathDue(PersonView.Of(person));

    private const float FallbackLifespan = 100f;
    private static readonly Dictionary<string, float> LifespanBySpecies = new();
    private static object _lifespanWorld;

    // 物种的天年：先看一个在世的同物种单位(含亚种基因、特质)，没有就看物种基因里的寿命，再没有按一百年
    public static float SpeciesLifespan(string species)
    {
        if (!ReferenceEquals(_lifespanWorld, World.world))
        {
            _lifespanWorld = World.world;
            LifespanBySpecies.Clear();
        }
        string key = species ?? "";
        if (LifespanBySpecies.TryGetValue(key, out float known)) return known;
        float lifespan = 0f;
        try
        {
            foreach (Actor actor in World.world?.units ?? Enumerable.Empty<Actor>())
            {
                if (actor?.data == null || actor.asset?.id != key || !actor.isAlive()) continue;
                lifespan = actor.stats?["lifespan"] ?? 0f;
                if (lifespan > 0f) break;
            }
        }
        catch
        {
            // 遍历时单位列表变了：按物种基因算
        }
        if (!(lifespan > 0f))
            foreach (GenomePart part in AssetManager.actor_library.get(key)?.genome_parts ?? new HashSet<GenomePart>())
                if (string.Equals(part.id, "lifespan", StringComparison.OrdinalIgnoreCase)) lifespan = part.value;
        if (!(lifespan > 0f) || float.IsNaN(lifespan)) lifespan = FallbackLifespan;
        LifespanBySpecies[key] = lifespan;
        return lifespan;
    }

    public static float NativeDeathChance(int age, float lifespan)
    {
        if (lifespan <= 0f || float.IsNaN(lifespan) || age <= lifespan) return 0f;
        // Same age curve as Actor.checkNaturalDeath, sampled in the existing
        // annual genealogy queue rather than adding a per-frame census.
        return Math.Min(0.9f, (float)(1d / (1d + Math.Exp(-5d * ((age - lifespan) / lifespan - 0.5d)))));
    }
}
