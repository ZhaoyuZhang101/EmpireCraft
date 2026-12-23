using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.ActorAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 战时临时职位：一国(帝国按中央算)谋划开战或卷入战争时拜统帅与粮草官，太平(不再交战、也不再谋划开战)时罢去——
//   · 统帅：挑兵略最好的人(在任官员、宗室优先；君主兵略最好时御驾亲征)。本国各军攻守兵力按其兵略加成
//     (兵略每点 +0.8%，最多 +20%，见 FrontSystem.ResolveCity)；就地征粮由统帅发起(见 LogisticsSystem)；
//   · 粮草官：挑治事最好的人(不选君主与统帅)。补给按其治事加成(每点 +1%，最多 +20%)，军粮按其治事省一些(每点 0.8%，最多两成)。
// 官名按时代、文化与这仗的性质定，写在 Locales 里，本文化没配的退回制度线(Huaxia、Roma、Arabic、Youmu)，再退回通用名(generic)：
//   统帅 war_commander_<范围>_<类别>：古代 attack 出征、annex 吞并之战、defend 守土、rebellion 平叛(含讨伐不臣)、
//        barbarian 征讨异族、raid 劫掠(annex、barbarian、raid 没配时按 attack)；现代 modern / modern_defend / modern_rebellion；
//   粮草官 war_quartermaster_<范围>_<ancient 或 modern>。
public static class WarCommandSystem
{
    private const float PerWarfare = 0.008f;
    private const float MaxBonus = 0.2f;
    private const float SupplyPerStewardship = 0.01f;
    private const float SavingPerStewardship = 0.008f;

    private static readonly HashSet<EmpireWarType> Rebellions = new()
    {
        EmpireWarType.派系叛乱, EmpireWarType.地方叛乱, EmpireWarType.民族叛乱, EmpireWarType.宗教叛乱,
        EmpireWarType.地方独立, EmpireWarType.附庸独立, EmpireWarType.清君侧
    };

    // 讨伐不臣：中央是攻方，同样算平叛
    private static readonly HashSet<EmpireWarType> Punitive = new() { EmpireWarType.伐不臣, EmpireWarType.不奉诏 };

    private static Kingdom Realm(Kingdom kingdom) => FrontSystem.Realm(kingdom);

    private static Actor Living(long id)
    {
        Actor actor = id >= 0 ? World.world?.units?.get(id) : null;
        return actor?.data != null && !actor.isRekt() && actor.isAlive() ? actor : null;
    }

    public static Actor Commander(Kingdom kingdom)
    {
        Kingdom realm = Realm(kingdom);
        return realm?.data == null ? null : Living(realm.GetOrCreate().war_commander_id);
    }

    // 统帅这个人(按人)：有实体的同 Commander；御驾亲征的君主没有实体时(君主改纯数据的国，见 KingdomRulers)
    // 统帅编号记的是他的人物编号，按在位的君主认——亲征只是挂帅加成，不为这个落成
    public static PersonView CommanderPerson(Kingdom kingdom)
    {
        Kingdom realm = Realm(kingdom);
        if (realm?.data == null) return default;
        long id = realm.GetOrCreate().war_commander_id;
        if (id < 0) return default;
        Actor body = Living(id);
        if (body != null) return PersonView.Of(body);
        if (KingdomRulers.DataMode(realm))
        {
            PersonView ruler = realm.RulerPerson();
            if (ruler.Alive && ruler.Id == id) return ruler;
        }
        return Folded(id, realm);
    }

    // 拜了帅、拜了粮草官的人没有实体(纯净地图下按人挑的数据官员、名将、宗室，或落成办事后租约过了并回的，见 CourtBodies)：
    // 按人物编号认，照旧在职，不然每月当成出缺另拜、又为挂帅落成一回。并回后又为别的事落成换了编号的，编号由
    // RulerKeys.Rekeyed 跟到新编号；万一没跟上，按旧编号认回族谱、有了新实体的也认他
    private static PersonView Folded(long id, Kingdom realm)
    {
        if (!PureMapMode.Enabled || id < 0) return default;
        PersonView person = PersonView.Of(id, -1L);
        return person.Exists && person.Alive && person.Kingdom == realm ? person : default;
    }

    public static Actor Quartermaster(Kingdom kingdom)
    {
        Kingdom realm = Realm(kingdom);
        return realm?.data == null ? null : Living(realm.GetOrCreate().war_quartermaster_id);
    }

    // 粮草官这个人(按人：并回了人口的照旧认，见 Folded)
    public static PersonView QuartermasterPerson(Kingdom kingdom)
    {
        Kingdom realm = Realm(kingdom);
        if (realm?.data == null) return default;
        long id = realm.GetOrCreate().war_quartermaster_id;
        Actor body = Living(id);
        return body != null ? PersonView.Of(body) : Folded(id, realm);
    }

    public static string TitleOf(Kingdom kingdom)
    {
        Kingdom realm = Realm(kingdom);
        string key = realm?.data == null ? null : realm.GetOrCreate().war_commander_title;
        return string.IsNullOrEmpty(key) ? "" : LM.Get(key);
    }

    public static string QuartermasterTitleOf(Kingdom kingdom)
    {
        Kingdom realm = Realm(kingdom);
        string key = realm?.data == null ? null : realm.GetOrCreate().war_quartermaster_title;
        return string.IsNullOrEmpty(key) ? "" : LM.Get(key);
    }

    // 统帅对本国各军兵力的加成
    public static float Factor(Kingdom kingdom)
    {
        PersonView commander = CommanderPerson(kingdom);
        // 宗主派了官进驻的藩国，军队归他带(见 SubTianxia)
        if (SubTianxia.Resident(kingdom) is { Alive: true } resident) return BonusOf(resident);
        // 兼镇的都督会打仗的，所统几镇按他的算(见 CommandAreaSystem)
        return Mathf.Max(CommandAreaSystem.Factor(kingdom), !commander.Alive ? 1f : BonusOf(commander));
    }

    internal static float BonusOf(PersonView person) => 1f + Mathf.Min(MaxBonus, Mathf.Max(0, person.Stat("warfare")) * PerWarfare);

    // 粮草官对补给的加成、对军粮的节省
    public static float QuartermasterSupply(Kingdom kingdom)
    {
        PersonView quartermaster = QuartermasterPerson(kingdom);
        return !quartermaster.Alive ? 0f : Mathf.Min(MaxBonus, Mathf.Max(0, quartermaster.Stat("stewardship")) * SupplyPerStewardship);
    }

    public static float QuartermasterSaving(Kingdom kingdom)
    {
        PersonView quartermaster = QuartermasterPerson(kingdom);
        return !quartermaster.Alive ? 0f : Mathf.Min(MaxBonus, Mathf.Max(0, quartermaster.Stat("stewardship")) * SavingPerStewardship);
    }

    // 每月(CorpsSystem 月度结算里逐国调用；开战时 WarGoalSystem 也立即调一次)：交战或谋划开战、缺人的补拜；太平了罢去
    public static void MonthTick(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || Realm(kingdom) != kingdom) return;
        var data = kingdom.GetOrCreate();
        bool war = kingdom.hasEnemies() || CityPopulationSystem.IsMobilizing(kingdom);
        if (!war)
        {
            if (data.war_commander_id >= 0 || data.war_quartermaster_id >= 0) Dismiss(kingdom);
            return;
        }
        PersonView commander = CommanderPerson(kingdom);
        // 有都督诸军的，挂帅的就是他(见 CommandAreaSystem)
        PersonView supreme = CommandAreaSystem.SupremeHolder(kingdom);
        if (supreme.Alive && supreme.Id > 0 && supreme.Id != data.war_commander_id &&
            (supreme.Body != null ? supreme.Body.kingdom == kingdom : supreme.Kingdom == kingdom))
        {
            data.war_commander_id = supreme.Id;
            data.war_commander_title = TitleKey(kingdom, MainWar(kingdom));
            Announce(kingdom, supreme, LM.Get(data.war_commander_title), "war_commander_appointed");
            commander = supreme;
        }
        if (!commander.Alive || commander.Body != null && commander.Body.kingdom != kingdom) Appoint(kingdom);
        PersonView quartermaster = QuartermasterPerson(kingdom);
        if (!quartermaster.Alive || quartermaster.Kingdom != kingdom || quartermaster.Id == data.war_commander_id)
            AppointQuartermaster(kingdom);
    }

    public static void Appoint(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.units == null) return;
        PersonView pick = Best(kingdom, "warfare", actor => actor.warfare, -1L);
        // 君主兵略最好(或无人可用)时御驾亲征；幼主、被挟制的不亲征，帝国的辅政权臣兵略够就由他挂帅
        // 君主有实体的照实体比兵略；没有实体的君主(见 KingdomRulers)按人比，见下；幼主按人判
        Actor king = kingdom.RulerBody();
        Empire empire = kingdom.GetEmpire();
        bool sidelined = RulerQualitySystem.IsMinor(kingdom.RulerPerson()) || empire?.CoreKingdom == kingdom && empire.data.is_been_controlled;
        if (king?.data != null && !king.isRekt() && king.isAlive() && !sidelined &&
            (!pick.Alive || king.warfare >= Skill(pick, "warfare", actor => actor.warfare))) pick = PersonView.Of(king);
        // 辅政权臣按人认(纯净地图下多半没有实体)：兵略够、真由他挂帅时才落成(见 Empire.TakePowerfulMinister)
        // 在不在朝按官职所属认(中枢官挂在核心国就算，同 Empire.IsCentralMinister)；有小人的模式照旧看人在哪
        PersonView regentView = sidelined && empire?.CoreKingdom == kingdom ? CourtSystem.MinisterPerson(empire) : default;
        bool atCourt = regentView.Body != null && !PureMapMode.Enabled
            ? regentView.Body.kingdom == kingdom
            : EmpireCraft.Scripts.Regimes.FactionPeople.KingdomOf(regentView) == kingdom || regentView.GetOffice()?.meta_object == kingdom;
        bool grown = regentView.Body != null ? !RealisticAgeSystem.IsMinor(regentView.Body) : regentView.Adult;
        if (regentView.Alive && atCourt && grown &&
            (!pick.Alive || (regentView.Body != null ? regentView.Body.warfare : regentView.Stat("warfare")) >= Skill(pick, "warfare", actor => actor.warfare)))
        {
            // 没有实体的这时落成并迁到京城(见 Empire.TakePowerfulMinister)；纯净地图下住在别处的也迁来挂帅
            bool fresh = regentView.Body == null;
            Actor regent = regentView.Body ?? empire.TakePowerfulMinister();
            if (PureMapMode.Enabled && !fresh) empire.SeatMinisterAtCourt(regent);
            if (regent?.data != null && regent.kingdom == kingdom) pick = PersonView.Of(regent);
            // 落成了却挂不了帅(迁不进京城)：当场并回人口，不白留在地图上
            else PersonRef.Release(regent, fresh);
        }
        var data = kingdom.GetOrCreate();
        // 没有实体的君主(君主改纯数据的国)：兵略最好(或无人可用)时一样御驾亲征，统帅记他的人物编号，不为挂帅落成(见 CommanderPerson)
        PersonView monarch = kingdom.RulerPerson();
        if (king == null && monarch.Virtual && monarch.Id > 0 && !sidelined && KingdomRulers.DataMode(kingdom) &&
            (!pick.Alive || monarch.Stat("warfare") >= Skill(pick, "warfare", actor => actor.warfare)))
        {
            data.war_commander_id = monarch.Id;
            data.war_commander_title = TitleKey(kingdom, MainWar(kingdom));
            string title = LM.Get(data.war_commander_title);
            if (!Announced.TryGetValue((kingdom.id, "war_commander_appointed"), out long last) || last != monarch.Id)
            {
                if (Announced.Count > 2000) Announced.Clear();
                Announced[(kingdom.id, "war_commander_appointed")] = monarch.Id;
                TranslateHelper.LogEventOnly(string.Format(LM.Get("war_commander_appointed"), kingdom.GetKingdomName(), monarch.Name, title), kingdom);
                monarch.Note(string.Format(LM.Get("personal_history_war_commander"), kingdom.GetKingdomName(), title));
            }
            return;
        }
        if (!pick.Alive || pick.Id <= 0) return;
        data.war_commander_id = pick.Id;
        data.war_commander_title = TitleKey(kingdom, MainWar(kingdom));
        Announce(kingdom, pick, LM.Get(data.war_commander_title), "war_commander_appointed");
    }

    private static void AppointQuartermaster(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.units == null) return;
        var data = kingdom.GetOrCreate();
        PersonView pick = Best(kingdom, "stewardship", actor => actor.stewardship, data.war_commander_id);
        if (!pick.Alive || pick.Id <= 0) return;
        data.war_quartermaster_id = pick.Id;
        data.war_quartermaster_title = QuartermasterKey(kingdom);
        Announce(kingdom, pick, LM.Get(data.war_quartermaster_title), "war_quartermaster_appointed");
    }

    // 某项能力：有实体的读实体，没有实体的读人物表
    private static float Skill(PersonView person, string stat, global::System.Func<Actor, int> skill) =>
        person.Body != null ? skill(person.Body) : person.Stat(stat);

    // 本国成年人里某项能力最好的(在任官员 +3、贵族宗室 +2)，不选君主与 exclude。
    // 纯净地图下(2026-12-03 7.6 收尾)在任官员、名将、宗室都不再留实体，地图上多半只剩兵和刚为办事落成的人：
    // 另按人列本国在任官员、没有实体的候补官员(做过官、有科名的)、名将名臣、宗室子弟，挂帅记人物编号，不为这个落成
    // (按人认见 CommanderPerson/QuartermasterPerson；真要实体的凯旋受赏那时才落成)
    private static PersonView Best(Kingdom kingdom, string stat, global::System.Func<Actor, int> skill, long exclude)
    {
        Actor pick = null;
        float best = float.MinValue;
        foreach (Actor actor in kingdom.units)
        {
            if (actor?.data == null || actor.isRekt() || !actor.isAlive() || !actor.isAdult() || actor.IsRulerPerson() ||
                actor.id == exclude || actor.asset == null || !actor.asset.civ || CityPopulationSystem.IsVehicle(actor)) continue;
            float score = skill(actor) + (actor.IsOnOffice() ? 3f : 0f) + (EmpireCaftActorJudgeClass.IsNoble(actor) ? 2f : 0f);
            if (score <= best) continue;
            best = score;
            pick = actor;
        }
        PersonView chosen = PersonView.Of(pick);
        if (!PureMapMode.Enabled) return chosen;
        var seen = new HashSet<long>();
        void Consider(PersonView person, bool royal)
        {
            // 有实体的上面已比过
            if (person.Body != null || !person.Alive || person.Id <= 0 || person.Id == exclude || !seen.Add(person.Id)) return;
            if (!person.Adult || person.IsKing || person.Kingdom != kingdom) return;
            float score = person.Stat(stat) + (person.InOffice ? 3f : 0f) + (royal ? 2f : 0f);
            if (score <= best) return;
            best = score;
            chosen = person;
        }
        foreach (PersonView person in CourtSystem.CoreOfficeHolders(kingdom)) Consider(person, false);
        foreach (PersonView person in EmpireCraft.Scripts.HelperFunc.OfficeCandidateRoster.DataPeople(new[] { kingdom })) Consider(person, false);
        foreach (TalentRecord record in FamousTalentSystem.Alive().Where(record => record.kingdom_id == kingdom.id).ToList())
            Consider(FamousTalentSystem.ViewOf(record), false);
        foreach (PersonView person in EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.HeirCandidatePeople(kingdom))
            Consider(person, true);
        return chosen;
    }

    // 同一个人再被拜同一职(战事停了又起、罢了又拜)不再报
    private static readonly Dictionary<(long, string), long> Announced = new();

    // 按人报(没有实体的生平记进族谱，见 PersonView.Note)
    private static void Announce(Kingdom kingdom, PersonView person, string title, string logKey)
    {
        if (Announced.TryGetValue((kingdom.id, logKey), out long last) && last == person.Id) return;
        if (Announced.Count > 2000) Announced.Clear();
        Announced[(kingdom.id, logKey)] = person.Id;
        TranslateHelper.LogEventOnly(string.Format(LM.Get(logKey), kingdom.GetKingdomName(), person.Name, title), kingdom);
        person.Note(string.Format(LM.Get("personal_history_war_commander"), kingdom.GetKingdomName(), title));
    }

    private static void Dismiss(Kingdom kingdom)
    {
        var data = kingdom.GetOrCreate();
        foreach ((long id, string title) in new[] { (data.war_commander_id, data.war_commander_title),
                     (data.war_quartermaster_id, data.war_quartermaster_title) })
        {
            // 按人记(亲征的君主可以没有实体)
            PersonView former = id >= 0 ? PersonView.Of(id, -1L) : default;
            if (former.Alive && !string.IsNullOrEmpty(title))
                former.Note(string.Format(LM.Get("personal_history_war_commander_dismissed"), LM.Get(title)));
        }
        data.war_commander_id = -1L;
        data.war_commander_title = "";
        data.war_quartermaster_id = -1L;
        data.war_quartermaster_title = "";
    }

    // 这国眼下主打的那场仗(主攻或主守优先)；只在谋划开战时为 null
    private static War MainWar(Kingdom kingdom)
    {
        War fallback = null;
        foreach (War war in kingdom.getWars())
        {
            if (war?.data == null || war.hasEnded()) continue;
            if (war.main_attacker == kingdom || war.main_defender == kingdom) return war;
            fallback ??= war;
        }
        return fallback;
    }

    private static string Kind(Kingdom kingdom, War war)
    {
        bool attacking = war == null || war.isAttacker(kingdom);
        EmpireWarType type = war?.GetEmpireWarType() ?? EmpireWarType.None;
        bool rebellion = war != null && (!attacking && (war.getAsset() == WarTypeLibrary.rebellion || Rebellions.Contains(type)) ||
                                         attacking && Punitive.Contains(type));
        if (ModernStability.IsModern(kingdom))
            return rebellion ? "modern_rebellion" : attacking ? "modern" : "modern_defend";
        if (rebellion) return "rebellion";
        if (!attacking) return "defend";
        WarGoal goal = WarGoalSystem.Get(war);
        if (goal == WarGoal.劫掠) return "raid";
        Kingdom enemy = war == null ? CityPopulationSystem.EnemyOf(kingdom) : war.main_defender;
        string ours = CultureService.GetRealmCulture(kingdom), theirs = CultureService.GetRealmCulture(enemy);
        // 蛮夷之战按天下(见 CultureService.SameKin)不按制度线：同一线里的异族(法兰克打林地部族)也算，同一天下的不算
        if (type == EmpireWarType.攘夷 || CultureService.IsValidCulture(ours) && CultureService.IsValidCulture(theirs) &&
            !CultureService.SameKin(ours, theirs)) return "barbarian";
        return goal == WarGoal.吞并 ? "annex" : "attack";
    }

    // 凯旋受赏(群友 2026-11-22 "集结规模十万及以上主将为大元帅，获胜赐爵，可册封名将")：一场仗打赢了(议和不算)，
    // 胜方主战之国的统帅——
    //   · 记一笔军功名望(TriumphRenown，按军中兵数加到三倍)；
    //   · 十万之师(WarMuster.GrandHost)的统帅：朝廷有空着的虚封爵位就赐一个(武爵在前)；这一国的名将不满 TriumphFamousCap 位、
    //     他自己还不是名将的，册为名将(FamousTalentSystem.Bestow)。
    // 君主亲征的不自封；已经有爵的不再赐。
    private const float TriumphRenown = 30f;
    private const int TriumphFamousCap = 3;

    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (!CorpsSystem.Enabled || war?.data == null) return;
        Kingdom main = winner == WarWinner.Attackers ? war.main_attacker : winner == WarWinner.Defenders ? war.main_defender : null;
        if (main?.data == null || main.isRekt()) return;
        try
        {
            Kingdom realm = Realm(main) ?? main;
            // 统帅按人认(纯净地图下多半没有实体，见 Best)
            PersonView person = CommanderPerson(realm);
            if (!person.Alive || KingdomRulers.IsRulerOf(person, realm)) return;
            Actor commander = person.Body;
            float host = Host(realm);
            float renown = TriumphRenown * Mathf.Clamp(host / 20000f, 0.5f, 3f);
            Kingdom foe = winner == WarWinner.Attackers ? war.main_defender : war.main_attacker;
            string title = TitleOf(realm), foeName = foe?.GetKingdomName() ?? "";
            if (commander == null && host < WarMuster.GrandHost)
            {
                // 没有实体的统帅：军功名望、生平按人记，不为这个落成
                person.AddRenown(Mathf.RoundToInt(renown));
                person.Note(string.Format(LM.Get("personal_history_triumph"), title, foeName));
                return;
            }
            // 十万之师的统帅要赐爵、册名将(爵位还按实体记)：没有实体的这时才落成
            if (commander == null && person.Identity != null) commander = PersonRef.Take(person.Identity, null, out _);
            if (commander == null) return;
            RenownSystem.OnBattle(commander, renown);
            if (host < WarMuster.GrandHost)
            {
                commander.RecordPersonalHistory(string.Format(LM.Get("personal_history_triumph"), title, foeName));
                return;
            }
            string text = string.Format(LM.Get("war_triumph_history"), realm.GetKingdomName(), title, commander.getName(), foeName);
            Empire empire = realm.GetEmpire();
            if (empire != null && !empire.isRekt() && !commander.HasHonoraryPeerage())
                foreach (string key in (realm.GetRegime()?.virtual_honorary_peerages ?? new List<string>())
                         .OrderBy(key => key.Contains("wujun") || key.Contains("zhongyong") ? 0 : 1))
                    if (!empire.IsHonoraryPeerageReserved(key) && commander.GrantHonoraryPeerage(empire, key)) break;
            long empireId = empire?.id ?? -1L;
            if (!FamousTalentSystem.IsFamous(commander) &&
                FamousTalentSystem.Alive().Count(record => record.kind == TalentKind.General &&
                                                           (empireId >= 0L ? record.empire_id == empireId : record.kingdom_id == realm.id)) < TriumphFamousCap)
                FamousTalentSystem.Bestow(commander, TalentKind.General);
            commander.RecordPersonalHistory(string.Format(LM.Get("personal_history_triumph"), title, foeName));
            EventRecorder.Record(realm, text, commander);
        }
        catch (global::System.Exception exception)
        {
            NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][凯旋受赏] 结算失败: {exception.Message}");
        }
    }

    // 本国(帝国中央连同各成员国)军中的兵
    private static float Host(Kingdom kingdom)
    {
        Empire empire = kingdom.GetEmpire();
        IEnumerable<Kingdom> sides = empire?.CoreKingdom == kingdom && empire.kingdoms_list != null
            ? empire.kingdoms_list : new List<Kingdom> { kingdom };
        float total = 0f;
        foreach (Kingdom side in sides)
        {
            if (side?.data == null || side.isRekt()) continue;
            foreach (EmpireCraft.Scripts.Data.CorpsData corps in CorpsSystem.Of(side))
                if (!corps.militia) total += Mathf.Max(0f, corps.strength);
        }
        return total;
    }

    private static string TitleKey(Kingdom kingdom, War war)
    {
        string kind = Kind(kingdom, war);
        // 十万之师(群友 2026-11-22 "集结规模十万及以上主将为大元帅")：寻常的进攻也用最高一档的官名
        if (kind == "attack" && Host(kingdom) >= WarMuster.GrandHost) kind = "annex";
        string[] kinds = kind switch
        {
            "annex" or "barbarian" or "raid" => new[] { kind, "attack" },
            "modern_defend" or "modern_rebellion" => new[] { kind, "modern" },
            _ => new[] { kind }
        };
        return Resolve(kingdom, "war_commander", kinds) ?? "war_commander_generic_attack";
    }

    private static string QuartermasterKey(Kingdom kingdom) =>
        Resolve(kingdom, "war_quartermaster", new[] { ModernStability.IsModern(kingdom) ? "modern" : "ancient" }) ??
        "war_quartermaster_generic_ancient";

    // 本文化 → 制度线 → 通用，找第一个配了的官名
    internal static string Resolve(Kingdom kingdom, string prefix, string[] kinds)
    {
        string culture = CultureService.GetRealmCulture(kingdom);
        string line = CultureService.IsValidCulture(culture) ? culture.GetInstitutionLine() : "";
        foreach (string scope in new[] { culture, line, "generic" })
        {
            if (string.IsNullOrEmpty(scope)) continue;
            foreach (string candidate in kinds)
            {
                string key = $"{prefix}_{scope}_{candidate}";
                if (LM.Has(key)) return key;
            }
        }
        return null;
    }
}
