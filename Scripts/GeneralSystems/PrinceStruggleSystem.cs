using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 夺嫡(皇帝的成年儿子之间争储、争位)：
//   · 实力：名望，加上统兵(是军团统领 +60)、封爵(每块封地 +30)、年纪(每岁 +0.5)；
//   · 废太子(每年)：太子之外最强的皇子比太子强三成以上时，皇帝有机会废太子、改立他(三分，昏聩、荒淫、暴虐之君加倍，
//     明君减半，皇帝年过五十再加五成)；被废的太子四分之一被赐死；
//   · 兵变夺位(每年)：皇帝年过四十五，统兵的皇子(或比太子强五成以上的)有一分五的机会发动兵变——诛杀太子、
//     逼皇帝退位(留作太上皇)，自立为帝；昏聩、暴虐之君加倍；
//   · 诸王争位(骤然驾崩或寿终而没有册立储君，见 RoyalHouseSystem)：一个月后新君已立，兄弟里最强的一位若不弱于新君八成，
//     有机会起兵——按实力比定胜负，胜则弑新君自立，败则被诛；新君年幼时他更敢动手；
//   · 怎么继的位记在纪年上(EmpireCraftHistory.succession_note)，世系图里标出来(见 DynastyLineageWindow)。
// 宫门之变(用户 2026-10-27 举"玄武门之变"，游戏里不写史名，按都城起名"某城宫门之变")：兵变夺位不再一掷成事——
//   皇子率本部(是军团统领的按所统军团的兵力，否则按实力折算的亲兵)伏于都城宫门，与京城禁军(空饷的不算，不奉诏的不出力)对垒，
//   伏击者占先手(兵力按一倍半算)：胜则诛太子、逼皇帝退位；败则皇子伏诛。胜负、兵力写进史书。
//   宫门之变、诸王争位兵败的皇子先按律以篡位论处(只处死本人，不连坐妻小，见 LawEvents)，再伏诛。
// 诸王之乱(用户举"八王之乱"，游戏里叫"诸王之乱")：诸王争位时，宗室里就藩为王(做着帝国成员国君主)的，实力不弱于新君六成的
//   各自起兵(至多四家，各打一场"某王争位之战"，标"诸王之乱")——谁攻下京城谁即位(见 CityPatch 藩王索取皇位)，余下的接着打新君；
//   没有就藩之王才照旧由最强的兄弟一掷定胜负。
public static class PrinceStruggleSystem
{
    private const float DeposeChance = 0.03f, CoupChance = 0.015f, ContestChance = 0.35f;
    private const int PendingMonths = 6;
    // 宫门之变：伏击者先手的兵力倍数、胜率上下限；没统兵的皇子每点实力折多少亲兵
    private const float AmbushFactor = 1.5f, MinCoupOdds = 0.15f, MaxCoupOdds = 0.9f, RetainersPerStrength = 40f;
    // 诸王之乱：起兵的门槛(实力是新君的几成)与至多几家
    private const float PrinceRiseRatio = 0.6f;
    private const int MaxPrinces = 4;

    public const string NoteDeposed = "deposed", NoteCoup = "coup", NoteStrife = "strife", NotePalaceCoup = "palace_coup",
        NoteUsurp = "usurp", NoteMilitaryCoup = "military_coup", NoteCourtChoice = "court_choice", NoteAcclaimed = "acclaimed",
        NotePartition = "partition", NoteEnthroned = "enthroned", NoteFled = "fled", NoteRaised = "raised",
        NoteRestoration = "restoration";

    private static readonly Dictionary<long, (double at, float severity)> Contests = new();

    public static void QueueContest(Empire empire, float severity)
    {
        if (empire?.data == null) return;
        Contests[empire.data.id] = (World.world.getCurWorldTime(), severity);
    }

    // 记下下一位君主是怎么继的位(新君即位时写进纪年，见 HistoryRecordSystem.RecordNewEmperorHistory)
    public static void Note(Kingdom kingdom, Actor successor, string note)
    {
        if (kingdom?.data == null || successor?.data == null) return;
        var data = kingdom.GetOrCreate();
        data.succession_note = note;
        data.succession_note_actor = successor.id;
        data.succession_note_identity = successor.GetPersonalIdentity()?.id ?? -1L;
    }

    // 下一位君主可以是没有实体的人(后宫争储改立的虚拟皇子)：按族谱身份记，即位落成时认得出
    public static void Note(Kingdom kingdom, PersonView successor, string note)
    {
        if (successor.Body != null)
        {
            Note(kingdom, successor.Body, note);
            return;
        }
        if (kingdom?.data == null || successor.Identity == null) return;
        var data = kingdom.GetOrCreate();
        data.succession_note = note;
        data.succession_note_actor = -1L;
        data.succession_note_identity = successor.Identity.id;
    }

    private static float Strength(Actor actor) =>
        actor?.data == null ? 0f
            : actor.renown + (CorpsSystem.IsGeneral(actor) ? 60f : 0f) + (actor.GetOwnedTitle()?.Count ?? 0) * 30f +
              Mathf.Min(actor.getAge(), 60) * 0.5f;

    // 人物视图的实力：有实体的同上；虚拟族人没有封地，算名望(按并回人口时记下的折算)、年纪，挂名统着军的同样加握兵的一份
    // (见 CorpsSystem.Generals)
    private static float PersonStrength(PersonView person) =>
        person.Body != null ? Strength(person.Body)
            : !person.Alive ? 0f : person.Renown + (CorpsSystem.IsGeneral(person) ? 60f : 0f) + Mathf.Min(person.Age, 60) * 0.5f;

    // 成年：同虚拟族人的口径(族谱十六岁，见 KinRoster.AdultAge)。原版 isAdult 按亚种的成年年龄，与族谱对不上时
    // 十六七岁的虚拟皇子按族谱算成年、落成后复核又不算，落成→并回来回空转
    private static bool Grown(Actor actor) => actor.isAdult() || actor.getAge() >= KinRoster.AdultAge;

    private static bool IsPrince(Actor son, Empire empire) =>
        son?.data != null && !son.isRekt() && son.isAlive() && son.isSexMale() && Grown(son) &&
        !son.IsRulerPerson() && son.kingdom?.GetEmpire() == empire;

    // 成年皇子连族谱里的虚拟族人一起数(纯净地图下多不在地图上；以前只数地图上的，"两位以上成年皇子"几乎永远不成立，
    // 废太子、宫门之变从不发生)
    private static List<PersonalClanIdentity> PrincePeople(Empire empire, PersonView emperor) =>
        (emperor.Body != null ? KinRoster.Children(emperor.Body) : KinRoster.Children(emperor.Identity)).Where(person => KinRoster.Counts(person,
            son => son.sex == ActorSex.Male && son.age >= KinRoster.AdultAge && KinRoster.KingdomOf(son)?.GetEmpire() == empire,
            son => IsPrince(son, empire))).ToList();

    private static float Mood(PersonView emperor) => RulerQualitySystem.Of(emperor) switch
    {
        RulerQualitySystem.Grade.Wise => 0.5f,
        RulerQualitySystem.Grade.Fatuous or RulerQualitySystem.Grade.Dissolute or RulerQualitySystem.Grade.Tyrant => 2f,
        _ => 1f
    };

    public static void Yearly(Empire empire)
    {
        // 皇帝按人认(君主改纯数据后多没有实体，见 KingdomRulers)：掷骰之前只读人物视图，掷中了才请他本人出面
        PersonView emperorPerson = empire == null ? default : empire.EmperorPerson;
        Kingdom core = empire?.CoreKingdom;
        if (!emperorPerson.Alive || core?.data == null ||
            !EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKing.NeedSuccession(core)) return;
        // 秘密立储：谁是储君无人知晓，废太子、宫门之变都没了由头(见 LateImperialSystem)
        if (LateImperialSystem.SecretSuccession(core)) return;
        List<PersonalClanIdentity> people = PrincePeople(empire, emperorPerson);
        if (people.Count < 2) return;
        // 储君按人认(立储不落成，没有实体的也算)：先按族谱身份比，掷中了皇子落成时一起落成
        long heirIdentity = core.GetHeirPerson().Identity?.id ?? -1L;
        if (heirIdentity <= 0 || people.All(person => person.id != heirIdentity)) return;
        float mood = Mood(emperorPerson);
        // 先掷骰：两样都掷不中就不必把虚拟皇子落成实体(掷法、概率同以前)
        float coupRoll = UnityEngine.Random.value, deposeRoll = UnityEngine.Random.value;
        bool coupRolled = emperorPerson.Age >= 45 && coupRoll < CoupChance * (mood > 1f ? 2f : 1f);
        bool deposeRolled = deposeRoll < DeposeChance * mood * (emperorPerson.Age >= 50 ? 1.5f : 1f);
        if (!coupRolled && !deposeRolled) return;
        Actor emperor = KingdomRulerSummon.Take(empire, null, out bool freshEmperor);
        if (emperor == null) return;
        try
        {
            Struggle(empire, core, emperor, people, heirIdentity, coupRolled, deposeRolled);
        }
        finally
        {
            if (emperor.isAlive()) KingdomRulerSummon.Release(emperor, freshEmperor);
        }
    }

    private static void Struggle(Empire empire, Kingdom core, Actor emperor, List<PersonalClanIdentity> people, long heirIdentity,
        bool coupRolled, bool deposeRolled)
    {
        // 掷中了也只按人物视图比，不把皇子全部落成(2026-12-01)：太子、皇子按族谱认，实力按人物视图算(虚拟族人没有封地，挂名统军的照样算握兵)。
        // 废太子用不着实体(改立的储君没有实体也立得上，生平记进族谱)；宫门之变只落成起兵的那一位，落成后照实体复核，
        // 不合格的当场并回人口、作罢——以前掷中就把成年皇子全部落成，比完都留在地图上
        List<PersonView> princes = people.Select(person => PersonView.Of(person)).Where(prince => prince.Alive).ToList();
        PersonView heir = princes.FirstOrDefault(prince => prince.Identity?.id == heirIdentity);
        if (!heir.Alive || princes.Count < 2) return;
        PersonView rival = princes.Where(prince => prince.Identity?.id != heirIdentity).OrderByDescending(PersonStrength).First();
        float ratio = PersonStrength(rival) / Mathf.Max(1f, PersonStrength(heir));
        // 兵变夺位(宫门之变)：起兵的皇子这时才落成
        if (coupRolled && (CorpsSystem.IsGeneral(rival) || ratio >= 1.5f))
        {
            Actor rebel = rival.Body ?? KinRoster.RealizeFirst(new[] { rival.Identity }, son => IsPrince(son, empire), 1);
            if (rebel != null) GateCoup(empire, core, emperor, heir, rebel);
            return;
        }
        // 废太子
        if (ratio >= 1.3f && deposeRolled)
        {
            PersonView ruler = PersonView.Of(emperor);
            core.DesignateHeir(rival);
            core.SetHeir(rival);
            Note(core, rival, NoteDeposed);
            Record(empire, string.Format(LM.Get("prince_deposed_history"), emperor.getName(), heir.Name, rival.Name), emperor);
            Bio(heir, BiographySystem.Format("bio_heir_deposed", emperor.getName(), rival.Name), ruler);
            Bio(ruler, BiographySystem.Format("bio_emperor_deposed_heir", heir.Name, rival.Name), heir);
            Bio(rival, BiographySystem.Format("bio_became_heir", heir.Name), heir);
            if (UnityEngine.Random.value < 0.25f)
            {
                Record(empire, string.Format(LM.Get("prince_deposed_killed_history"), heir.Name), heir);
                Kill(heir, BiographySystem.Format("death_cause_deposed_heir", emperor.getName()), emperor, executed: true);
            }
        }
    }

    // 一句生平(大事)：地图上的照 BiographySystem.Note；没有实体的记进族谱(相关的人另记族谱身份)
    private static void Bio(PersonView who, string text, PersonView related)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (who.Body != null && (related.Body != null || related.Identity == null))
        {
            BiographySystem.Note(who.Body, text, related.Body);
            return;
        }
        if (who.Identity == null) return;
        who.Note(text, relatedActorId: related.Body?.id ?? -1L, relatedIdentityId: related.Identity?.id ?? -1L, major: true);
    }

    // 处死：地图上的照 BiographySystem.Kill；没有实体的按族谱处死(见 VirtualGenealogySystem.Kill)
    private static void Kill(PersonView victim, string cause, Actor killer, bool executed = false)
    {
        if (victim.Body != null) BiographySystem.Kill(victim.Body, cause, killer, executed: executed);
        else if (KinRoster.Virtual(victim.Identity)) VirtualGenealogySystem.Kill(victim.Identity, cause, true, PersonView.Of(killer));
    }

    // 宫门之变：皇子本部对京城禁军(太子没有实体的照族谱处死)
    private static void GateCoup(Empire empire, Kingdom core, Actor emperor, PersonView heir, Actor rival)
    {
        float rebels = PrinceForce(rival) * AmbushFactor, guards = GuardForce(core);
        float odds = Mathf.Clamp(rebels / Mathf.Max(1f, rebels + guards), MinCoupOdds, MaxCoupOdds);
        string gate = string.Format(LM.Get("palace_gate_coup_name"), core.capital?.GetCityName() ?? core.GetKingdomName());
        if (UnityEngine.Random.value < odds)
        {
            Record(empire, string.Format(LM.Get("palace_gate_coup_history"), gate, rival.getName(), heir.Name, emperor.getName(),
                CorpsSystem.ShortStrength(rebels / AmbushFactor), CorpsSystem.ShortStrength(guards)), rival);
            Bio(PersonView.Of(rival), BiographySystem.Format("bio_prince_coup_winner", heir.Name), heir);
            Kill(heir, BiographySystem.Format("death_cause_coup", rival.getName()), rival);
            Install(empire, rival, NoteCoup);
        }
        else
        {
            Record(empire, string.Format(LM.Get("palace_gate_coup_failed_history"), gate, rival.getName(),
                CorpsSystem.ShortStrength(rebels / AmbushFactor), CorpsSystem.ShortStrength(guards)), rival);
            // 事败按律以篡位论处(只处死本人，不连坐妻小)；律法关闭、本政体无此律、律里没有死刑的，照旧伏诛(见 LawEvents)
            LawEvents.FailedUsurper(rival, core, "law_reason_failed_coup");
            BiographySystem.Kill(rival, BiographySystem.Format("death_cause_strife_lost", emperor.getName()), emperor, executed: true);
        }
        foreach (City city in core.cities?.ToList() ?? new List<City>())
        {
            CityStabilityData state = city?.data == null ? null : CityStabilitySystem.State(city);
            if (state != null) state.stability = Mathf.Max(0f, state.stability - 4f);
        }
    }

    // 皇子的本部：统兵的按所统军团，没统兵的按实力折算亲兵
    private static float PrinceForce(Actor prince)
    {
        CorpsData corps = CorpsSystem.CorpsOf(prince);
        return corps != null ? Mathf.Max(corps.strength, 1f) : Mathf.Max(1f, Strength(prince) * RetainersPerStrength);
    }

    // 京城禁军：空饷的不算，不奉诏的不出力
    private static float GuardForce(Kingdom core)
    {
        float sum = 0f;
        foreach (CorpsData corps in PalaceArmySystem.Palace(core))
            if (!PalaceArmySystem.Refuses(corps)) sum += corps.strength * PalaceArmySystem.RealShare(corps);
        return sum;
    }

    // 诸王之乱：宗室里就藩为王的各自起兵争位；返回起兵了几家
    private static int RiseOfPrinces(Empire empire, Actor emperor, float severity)
    {
        Kingdom core = empire.CoreKingdom;
        SpecificClan clan = empire.EmpireSpecificClan ?? emperor.GetSpecificClan();
        if (core?.data == null || clan == null || empire.kingdoms_list == null) return 0;
        float emperorStrength = Mathf.Max(1f, Strength(emperor)) / (emperor.isAdult() ? 1f : 1.5f);
        // 就藩之王按成员国的君主认(君主改纯数据后多没有实体，不在宗族的在世实体名单里，以前从那张名单里筛，
        // 纯净地图下一位也筛不到，诸王之乱永远起不来，见 KingdomRulers)：起兵的是他的国，名字、实力按人读，不必落成。
        // 共主兼领的只按主位那一国算一回
        long emperorIdentity = emperor.GetPersonalIdentity()?.id ?? -1L;
        List<(PersonView prince, Kingdom fief)> princes = empire.kingdoms_list.ToList()
            .Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom != core && kingdom.GetEmpire() == empire)
            .Select(kingdom => (prince: kingdom.RulerPerson(), fief: kingdom))
            .Where(item => item.prince.Alive && item.prince.Adult && item.prince.Body != emperor &&
                           (item.prince.Identity == null || item.prince.Identity.id != emperorIdentity) &&
                           KingdomRulers.RealmOf(item.prince) == item.fief && FactionPeople.ClanOf(item.prince) == clan &&
                           PersonStrength(item.prince) >= emperorStrength * PrinceRiseRatio)
            .OrderByDescending(item => PersonStrength(item.prince)).Take(MaxPrinces).ToList();
        var risen = new List<PersonView>();
        // 已被卷进这一轮别的王的争位之战(结盟、附庸跟着参战)的不再另起：另起会让那一场作罢(见 StartLocalRebelling)
        var engaged = new HashSet<Kingdom>();
        foreach ((PersonView prince, Kingdom fief) in princes)
        {
            if (UnityEngine.Random.value >= ContestChance * severity) continue;
            if (engaged.Contains(fief)) continue;
            if (!fief.StartLocalRebelling(EmpireCraft.Scripts.Enums.EmpireWarType.藩王索取皇位)) continue;
            War war = World.world.diplomacy.startWar(fief, core, WarTypeLibrary.normal);
            if (war?.data == null) continue;
            war.SetEmpireWarType(EmpireCraft.Scripts.Enums.EmpireWarType.藩王索取皇位);
            war.GetOrCreate().war_label = "princes";
            foreach (Kingdom kingdom in war._list_attackers.Concat(war._list_defenders)) engaged.Add(kingdom);
            WarCatalog.ApplyName(war);
            WarChronicle.Record(war, WarChronicle.Declare, string.Format(LM.Get("war_log_prince_rose"), prince.Name,
                fief.GetKingdomName(), emperor.getName()));
            risen.Add(prince);
        }
        if (risen.Count >= 2)
            Record(empire, string.Format(LM.Get("princes_strife_history"), empire.GetEmpireName(),
                string.Join(LM.Get("list_separator"), risen.Select(prince => prince.Name))), risen[0]);
        else if (risen.Count == 1)
            Record(empire, string.Format(LM.Get("prince_rose_history"), risen[0].Name, emperor.getName()), risen[0]);
        return risen.Count;
    }

    // 诸王争位：新君即位一个月后结算；半年内一直没有新君就作罢
    public static void Monthly()
    {
        foreach (var pair in Contests.ToList())
        {
            Empire empire = ModClass.EMPIRE_MANAGER?.get(pair.Key);
            if (empire?.data == null || Date.getMonthsSince(pair.Value.at) >= PendingMonths)
            {
                Contests.Remove(pair.Key);
                continue;
            }
            if (Date.getMonthsSince(pair.Value.at) < 1 || !empire.EmperorPerson.Alive) continue;
            Contests.Remove(pair.Key);
            // 要皇帝本人出面(比实力、胜败处置)：纯数据皇帝这时落成，办完并回(见 KingdomRulerSummon)
            Actor emperor = KingdomRulerSummon.Take(empire, null, out bool freshEmperor);
            if (emperor == null) continue;
            try
            {
                Contest(empire, emperor, pair.Value.severity);
            }
            finally
            {
                if (emperor.isAlive()) KingdomRulerSummon.Release(emperor, freshEmperor);
            }
        }
    }

    private static void Contest(Empire empire, Actor emperor, float severity)
    {
        // 有就藩之王的，起兵打仗(诸王之乱)
        if (RiseOfPrinces(empire, emperor, severity) > 0) return;
        PersonalClanIdentity identity = emperor.GetPersonalIdentity();
        if (identity == null) return;
        bool Rival(Actor actor) => actor?.data != null && actor.isAlive() && Grown(actor) && actor != emperor && !actor.IsRulerPerson() &&
                                   actor.kingdom?.GetEmpire() == empire;
        // 兄弟连族谱里的虚拟族人一起比，不落成(2026-12-01)：地图上的照实体判，虚拟族人按族谱(成年、在本帝国)，实力按人物视图算
        // (虚拟族人没有统兵、封地，名望按并回人口时记下的折算——落成后正是这个数)。真起兵(下面掷中)才落成最强的那一位，
        // 落成后复核不过的当场并回人口、作罢——以前把在世兄弟全部落成，比完都留在地图上
        PersonalClanIdentity rivalPerson = SpecificClanManager.GetSiblingsWithRelation(identity).Select(pair => pair.Item2)
            .Where(person => person != null && person.is_alive && person.sex == ActorSex.Male && KinRoster.Counts(person,
                virtualBrother => virtualBrother.age >= KinRoster.AdultAge && KinRoster.KingdomOf(virtualBrother)?.GetEmpire() == empire,
                Rival))
            .OrderByDescending(person => PersonStrength(PersonView.Of(person))).FirstOrDefault();
        if (rivalPerson == null) return;
        float ratio = PersonStrength(PersonView.Of(rivalPerson)) / Mathf.Max(1f, Strength(emperor)) * (emperor.isAdult() ? 1f : 1.5f);
        if (ratio < 0.8f || UnityEngine.Random.value >= ContestChance * severity) return;
        Actor rival = KinRoster.OnMap(rivalPerson) ? rivalPerson._actor : KinRoster.RealizeFirst(new[] { rivalPerson }, Rival, 1);
        if (rival == null) return;
        if (UnityEngine.Random.value < ratio / (ratio + 1f))
        {
            Record(empire, string.Format(LM.Get("prince_strife_win_history"), rival.getName(), emperor.getName()), rival);
            BiographySystem.Note(rival, BiographySystem.Format("bio_strife_winner", emperor.getName()), emperor);
            Install(empire, rival, NoteStrife);
            if (emperor.isAlive()) BiographySystem.Kill(emperor, BiographySystem.Format("death_cause_strife", rival.getName()), rival);
        }
        else
        {
            Record(empire, string.Format(LM.Get("prince_strife_lose_history"), rival.getName()), rival);
            BiographySystem.Note(emperor, BiographySystem.Format("bio_strife_suppressed", rival.getName()), rival);
            // 兵败按律以篡位论处，之后照旧伏诛(已被律法处死的不再杀，见 LawEvents)
            LawEvents.FailedUsurper(rival, empire.CoreKingdom, "law_reason_failed_strife");
            BiographySystem.Kill(rival, BiographySystem.Format("death_cause_strife_lost", emperor.getName()), emperor, executed: true);
        }
        foreach (City city in empire.CoreKingdom?.cities?.ToList() ?? new List<City>())
        {
            CityStabilityData state = city?.data == null ? null : CityStabilitySystem.State(city);
            if (state != null) state.stability = Mathf.Max(0f, state.stability - 6f);
        }
    }

    // 换上新君(照宫廷政变的做法：旧君离位，新君坐上君主官职)
    private static void Install(Empire empire, Actor successor, string note)
    {
        Kingdom core = empire.CoreKingdom;
        Note(core, successor, note);
        KingdomRulers.Vacate(core);
        OfficeObject office = core.GetOffice();
        if (office != null)
        {
            office.meta_object = core;
            office.SetActor(successor);
        }
        else KingdomRulers.Appoint(core, successor);
    }

    private static void Record(Empire empire, string text, Actor actor)
    {
        empire.RecordHistory(directContent: text, actorId: actor?.id ?? -1L);
        TranslateHelper.LogEventMessage(text, empire.CoreKingdom);
    }

    private static void Record(Empire empire, string text, PersonView person)
    {
        empire.RecordHistory(directContent: text, actorId: person.Body?.id ?? person.Identity?.actor_id ?? -1L);
        TranslateHelper.LogEventMessage(text, empire.CoreKingdom);
    }
}
