using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 论功行赏、败将问责(用户 2026-12-23 "胜利后论功行赏""目前的赏罚太薄弱了")。以前只有全国统帅打赢了记点名望，
// 兵满十万才赐爵、册名将，各军将领没有份，打败了也没人担责。数值在根目录 WarHonorsRules.json。
//   · 打仗时逐仗记账(记在战争上)：赢的一方各军统领按兵力分功，以少胜多、拿下城的加倍；输的一方同样分过。
//     大军主将(见 HostCommand)、全国统帅各按几成另记；
//   · 收场后的下个月论功：不在收场那一刻办，那时战争关系还没理完，处死、逼反会另起战端；
//   · 赏：按功分首功、次功、三等。升品秩、赏银、名望人人有份；首功赐爵(没有空着的虚爵就封、晋世爵)、册为名将，
//     次功也可赐爵。三军犒赏按国库发，发不足的军心怨望；
//   · 罚：过抵了功还多的，降级罚俸、夺职、下狱、处死，轻重看君主：贤君从宽，暴君昏君从严。寻常君主可准他戴罪立功，
//     过记着，下回打赢了一笔勾销，再败一并算。野心大的领兵将领听说要下狱、问斩，可能就地起兵；
//   · 君主亲征不自封、不自罚；议和收场的功打折，过照记。
public static class WarHonors
{
    private const string Tag = "[EmpireCraft][论功]";
    private static WarHonorsRules Rules => WarHonorsRules.Config;

    #region 记账

    // 一仗打完(FrontSystem.ResolveCity)。verdict 1 攻方胜、-1 守方胜；taken 城易了手
    public static void OnBattle(Kingdom attacker, Kingdom owner, List<(Kingdom kingdom, CorpsData corps)> attackers,
        List<(Kingdom kingdom, CorpsData corps)> holders, int verdict, float attack, float hold, bool taken)
    {
        try
        {
            War war = WarSituation.FindWar(attacker, owner);
            if (war?.data == null || verdict == 0) return;
            List<WarHonor> honors = war.GetOrCreate().war_honors ??= new List<WarHonor>();
            bool won = verdict > 0;
            Side(honors, won ? attackers : holders, Rules.Merit(won ? attack : hold, won ? hold : attack, taken && won), false);
            Side(honors, won ? holders : attackers, Rules.Fault(won ? hold : attack, won ? attack : hold, taken && won), true);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{Tag} 记功过失败: {exception.Message}");
        }
    }

    private static void Side(List<WarHonor> honors, List<(Kingdom kingdom, CorpsData corps)> side, float amount, bool fault)
    {
        if (side == null || side.Count == 0) return;
        float all = side.Sum(entry => Mathf.Max(0f, entry.corps.strength));
        // 同一位主将、统帅按他麾下各军的份合着记
        var above = new Dictionary<(long realm, long person, bool supreme), (PersonView person, float share)>();
        void Above(Kingdom realm, PersonView person, bool supreme, float share)
        {
            if (!person.Alive || person.Id <= 0) return;
            var key = (realm.id, person.Id, supreme);
            above[key] = (person, (above.TryGetValue(key, out var known) ? known.share : 0f) + share);
        }
        foreach ((Kingdom kingdom, CorpsData corps) in side)
        {
            if (corps.militia || corps.order_id >= 0 && !CorpsSystem.IsBanner(corps) || FrontSystem.Realm(kingdom) is not Kingdom realm) continue;
            float share = Rules.Share(corps.strength, all);
            PersonView general = CorpsSystem.GeneralView(corps);
            if (general.Alive) Add(honors, realm, general, corps.id, amount * share, fault, false, false);
            PersonView marshal = HostCommand.Marshal(HostCommand.Of(corps)), supreme = WarCommandSystem.CommanderPerson(realm);
            if (marshal.Alive && marshal.Id != general.Id) Above(realm, marshal, false, share);
            // 自己带兵、已是主将的统帅不重复记
            if (supreme.Alive && supreme.Id != general.Id && supreme.Id != marshal.Id) Above(realm, supreme, true, share);
        }
        foreach (var pair in above)
            Add(honors, World.world.kingdoms.get(pair.Key.realm), pair.Value.person, -1L,
                amount * Mathf.Min(1f, pair.Value.share) * (pair.Key.supreme ? Rules.supreme_share : Rules.marshal_share), fault, !pair.Key.supreme, pair.Key.supreme);
    }

    private static WarHonor Add(List<WarHonor> honors, Kingdom realm, PersonView person, long corps, float amount, bool fault, bool marshal, bool supreme)
    {
        if (realm?.data == null) return null;
        long identity = person.Identity?.id ?? -1L;
        WarHonor honor = honors.Find(item => item.realm == realm.id && (identity > 0 && item.identity == identity || item.actor == person.Id));
        if (honor == null) honors.Add(honor = new WarHonor { realm = realm.id, identity = identity, actor = person.Id });
        if (corps >= 0) honor.corps = corps;
        honor.marshal |= marshal;
        honor.supreme |= supreme;
        if (fault) honor.fault += amount;
        else honor.merit += amount;
        return honor;
    }

    #endregion

    #region 收场

    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (!CorpsSystem.Enabled || war?.data == null) return;
        try
        {
            List<WarHonor> honors = war.GetOrCreate().war_honors ?? new List<WarHonor>();
            Kingdom attacker = FrontSystem.Realm(war.main_attacker), defender = FrontSystem.Realm(war.main_defender);
            int Won(bool attacking) => winner == WarWinner.Attackers ? attacking ? 1 : -1 : winner == WarWinner.Defenders ? attacking ? -1 : 1 : 0;
            // 胜方主战之国的统帅，没上过阵也有运筹之功
            Kingdom main = winner == WarWinner.Attackers ? attacker : winner == WarWinner.Defenders ? defender : null;
            if (main?.data != null && !main.isRekt() && WarCommandSystem.CommanderPerson(main) is { Alive: true } supreme)
                Add(honors, main, supreme, -1L, Rules.Victory(WarCommandSystem.Host(main)), false, false, true);
            // 败方主战之国的统帅担总责，没上过阵也一样
            Kingdom loser = winner == WarWinner.Attackers ? defender : winner == WarWinner.Defenders ? attacker : null;
            if (loser?.data != null && loser != main && !loser.isRekt() && WarCommandSystem.CommanderPerson(loser) is { Alive: true } beaten)
                Add(honors, loser, beaten, -1L, Rules.Victory(WarCommandSystem.Host(loser)), true, false, true);
            foreach (IGrouping<long, WarHonor> group in honors.GroupBy(honor => honor.realm).ToList())
            {
                Kingdom realm = World.world.kingdoms.get(group.Key);
                if (realm?.data == null || realm.isRekt()) continue;
                bool attacking = realm == attacker || realm != defender &&
                    war.getAttackers().Any(kingdom => kingdom?.data != null && FrontSystem.Realm(kingdom) == realm);
                (realm.GetOrCreate().war_honor_cases ??= new List<WarHonorCase>()).Add(new WarHonorCase
                {
                    foe = (attacking ? war.main_defender : war.main_attacker)?.GetKingdomName() ?? "", won = Won(attacking), host = WarCommandSystem.Host(realm),
                    supreme_title = realm.GetOrCreate().war_commander_title ?? "", honors = group.ToList()
                });
            }
            war.GetOrCreate().war_honors = null;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{Tag} 收场失败: {exception.Message}");
        }
    }

    // 每月(见 WarCommandSystem.MonthTick)：一个月办一场仗的功过
    public static void MonthTick(Kingdom core)
    {
        List<WarHonorCase> cases = core.GetOrCreate().war_honor_cases;
        if (cases == null) return;
        if (cases.Count > 0)
        {
            WarHonorCase entry = cases[0];
            cases.RemoveAt(0);
            try
            {
                Settle(core, entry);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"{Tag} {core.GetKingdomName()} 论功出错：{exception}");
            }
        }
        if (cases.Count == 0) core.GetOrCreate().war_honor_cases = null;
    }

    private static PersonView PersonOf(WarHonor honor) => PersonView.Of(honor.actor, honor.identity);

    private static void Settle(Kingdom core, WarHonorCase entry)
    {
        float factor = entry.won > 0 ? 1f : entry.won == 0 ? Rules.peace : 0.5f;
        // 还在世、还在本朝的；君主不自封也不自罚
        List<(WarHonor honor, PersonView person, float merit)> all = entry.honors.Select(honor => (honor, person: PersonOf(honor), merit: honor.merit * factor))
            .Where(item => item.person.Alive && item.person.Id > 0 && !item.person.IsKing && item.person.Kingdom is Kingdom home && FrontSystem.Realm(home) == core).ToList();
        var guilty = new HashSet<WarHonor>();
        LogService.LogInfo($"{Tag} {core.GetKingdomName()} 与 {entry.foe} 收场({entry.won})：{entry.honors.Count}人在册、{all.Count}人在朝，过最大{all.Select(item => item.honor.fault).DefaultIfEmpty(0f).Max():0}，国库{core.GetMoney()}");
        foreach ((WarHonor honor, PersonView person, float merit) in all.OrderByDescending(item => item.honor.fault).ToList())
            if (Punish(core, entry, honor, person, merit)) guilty.Add(honor);
        // 打输了的不论功：守住一城的，已经抵了他的过
        if (entry.won >= 0) Reward(core, entry, all.Where(item => !guilty.Contains(item.honor) && item.person.Alive).ToList());
    }

    #endregion

    #region 赏

    private static void Reward(Kingdom core, WarHonorCase entry, List<(WarHonor honor, PersonView person, float merit)> all)
    {
        WarHonorsRules rules = Rules;
        List<(WarHonor honor, PersonView person, float merit)> order = all.Where(item => item.merit >= rules.third)
            .OrderByDescending(item => item.merit).ThenBy(item => item.person.Id).ToList();
        if (order.Count == 0) return;
        bool grand = entry.won > 0 && entry.host >= WarMuster.GrandHost;
        List<(WarHonor honor, PersonView person, float merit, int grade)> list = order.Select((item, place) => (item.honor, item.person, item.merit,
            // 十万之师得胜，统帅就是首功
            grade: grand && item.honor.supreme ? WarHonorsRules.First : rules.Grade(item.merit, place, order.Count))).ToList();
        // 赏功是国之大信：从国库现银里拨，不受平时留底的限制(至多拿出 purse 那么多)
        float owed = list.Sum(item => rules.Gold(item.merit, item.grade)), funded = rules.Funded(owed, core.GetMoney());
        int total = Mathf.RoundToInt(owed * funded);
        if (total <= 0 || !TreasurySystem.TrySpend(core, total, TreasuryCategory.Gift, discretionary: false)) funded = 0f;
        Dictionary<long, CorpsData> corps = CorpsSystem.All().Where(pair => FrontSystem.Realm(pair.kingdom) == core).GroupBy(pair => pair.corps.id)
            .ToDictionary(group => group.Key, group => group.First().corps);
        var ennobled = new List<string>();
        foreach ((WarHonor honor, PersonView person, float merit, int grade) in list)
        {
            person.AddMoney(Mathf.FloorToInt(rules.Gold(merit, grade) * funded));
            person.AddRenown(rules.Renown(merit));
            OfficialRankSystem.Shift(person, rules.ranks[grade - 1]);
            if (person.Identity != null) person.Identity.war_guilt = 0f;
            if (grade <= WarHonorsRules.Second && Ennoble(core, person, grade)) ennobled.Add(person.Name);
            // 功大的偶有赐国姓(见 SurnameGrantSystem)
            if (grade <= WarHonorsRules.Second) SurnameGrantSystem.ForMerit(core, person, grade);
            // 首功册名将；国中名将已满三位的，只提拔本来就在名册上的
            if (grade == WarHonorsRules.First && (FamousTalentSystem.IsFamous(person) || Generals(core) < 3)) FamousTalentSystem.Bestow(person, TalentKind.General);
            person.Note(string.Format(LM.Get("personal_history_honor_" + grade), Title(core, entry, honor), entry.foe), major: grade <= WarHonorsRules.Second);
            if (honor.corps >= 0 && corps.TryGetValue(honor.corps, out CorpsData own)) Hearten(own, funded);
        }
        (WarHonor honor, PersonView person, float merit, int grade) top = list[0];
        // 罗马的首功之将回京凯旋(见 CivicSystem)
        if (entry.won > 0) CivicSystem.Triumph(core, top.person, top.merit, entry.foe);
        string separator = LM.Get("list_separator");
        string text = string.Format(LM.Get(entry.won > 0 ? "war_honors_history" : "war_honors_peace_history"), core.GetKingdomName(), entry.foe, top.person.Name, list.Count);
        // 中文两句相连，别的语言空一格
        string gap = OverallHelperFunc.IsEnglishLanguage() || LocalizedTextManager.instance?.language == "ko" ? " " : "";
        if (ennobled.Count > 0) text += gap + string.Format(LM.Get("war_honors_ennobled"), string.Join(separator, ennobled));
        if (funded < rules.short_from) text += gap + LM.Get("war_honors_short");
        Report(core, text, top.person);
        LogService.LogInfo($"{Tag} {core.GetKingdomName()} 对 {entry.foe}({(entry.won > 0 ? "胜" : "和")})：" +
                           string.Join(" ", list.Select(item => $"{item.person.Name}{item.merit:0}功{item.grade}等")) + $"；赏银{total}，发{funded * 100f:0}%；授爵{ennobled.Count}");
    }

    private static int Generals(Kingdom core)
    {
        long empire = core.GetEmpire()?.id ?? -1L;
        return FamousTalentSystem.Alive().Count(record => record.kind == TalentKind.General && (empire >= 0L ? record.empire_id == empire : record.kingdom_id == core.id));
    }

    // 先赐空着的虚爵；没有虚爵可赐、已经有爵的，首功封或晋世爵
    private static bool Ennoble(Kingdom core, PersonView person, int grade)
    {
        Empire empire = core.GetEmpire();
        if (empire != null && !empire.isRekt() && !(person.Body?.HasHonoraryPeerage() ?? TerminalHost.HoldsTitle(person)) && TerminalHost.GrantTitle(empire, person)) return true;
        return grade == WarHonorsRules.First && GentrySystem.RewardMerit(core, person.Identity);
    }

    // 三军犒赏：发足的士气大振；赏薄的怨望，边镇的统领更跋扈
    private static void Hearten(CorpsData corps, float funded)
    {
        WarHonorsRules rules = Rules;
        if (funded < rules.short_from)
        {
            corps.loyalty = Mathf.Max(0f, corps.loyalty - rules.sulk);
            if (BorderPostSystem.Posted(corps)) corps.border_clout = Mathf.Min(100f, corps.border_clout + rules.sulk);
            return;
        }
        corps.loyalty = Mathf.Min(100f, corps.loyalty + rules.loyal * funded);
        corps.org = Mathf.Min(100f, corps.org + rules.org * funded);
        corps.veterancy = Mathf.Min(100f, corps.veterancy + rules.veteran * funded);
    }

    #endregion

    #region 罚

    // 君主严苛几倍、准他戴罪立功的机会几倍
    private static (float harsh, float pardon) Temper(PersonView ruler) => RulerQualitySystem.Of(ruler) switch
    {
        RulerQualitySystem.Grade.Wise => (0.8f, 1.8f),
        RulerQualitySystem.Grade.Weak or RulerQualitySystem.Grade.Minor => (0.7f, 1.3f),
        RulerQualitySystem.Grade.Fatuous or RulerQualitySystem.Grade.Dissolute => (1.25f, 0.6f),
        RulerQualitySystem.Grade.Tyrant => (1.6f, 0f),
        _ => (1f, 1f)
    };

    // 返回有没有治他的罪(戴罪立功的也算，这回不赏)
    private static bool Punish(Kingdom core, WarHonorCase entry, WarHonor honor, PersonView person, float merit)
    {
        WarHonorsRules rules = Rules;
        PersonView ruler = core.RulerPerson();
        if (!ruler.Alive || ruler.Id == person.Id) return false;
        (float harsh, float pardon) = Temper(ruler);
        float net = rules.Net(honor.fault, merit, entry.won, person.Identity?.war_guilt ?? 0f);
        int sentence = rules.Sentence(net, harsh);
        // 储君只夺兵权，不下狱、不问斩
        if (sentence > WarHonorsRules.Dismissed && core.IsHeir(person.Identity)) sentence = WarHonorsRules.Dismissed;
        if (sentence == WarHonorsRules.None) return false;
        string title = Title(core, entry, honor);
        CorpsData corps = CorpsSystem.CorpsOf(person);
        if (sentence >= WarHonorsRules.Dismissed && person.Identity != null && person.Identity.war_guilt <= 0f && UnityEngine.Random.value < rules.pardon * pardon)
        {
            // 过折半记着：再败两罪并罚
            person.Identity.war_guilt = net * 0.5f;
            OfficialRankSystem.Shift(person, -1);
            Tell(core, person, ruler, "pardoned", title, entry.foe, false);
            return true;
        }
        // 畏罪起兵
        if (sentence >= WarHonorsRules.Jailed && corps != null && CommandAreaSystem.Ambitious(person) && UnityEngine.Random.value < rules.flee && Flee(core, person, corps, entry.foe)) return true;
        if (person.Identity != null) person.Identity.war_guilt = 0f;
        OfficialRankSystem.Shift(person, -rules.demote * Math.Min(2, sentence));
        switch (sentence)
        {
            case WarHonorsRules.Demoted:
                int fine = (int)Math.Min(int.MaxValue, person.Money * rules.fine_share);
                person.AddMoney(-fine);
                if (fine > 0) core.AddMoney(fine, TreasuryCategory.RecoveredFunds);
                Tell(core, person, ruler, "demoted", title, entry.foe, false);
                break;
            case WarHonorsRules.Dismissed:
                Disarm(person);
                PersonalTieSystem.MakeRivals(person, ruler, PersonalTieSystem.CauseDismissed);
                Tell(core, person, ruler, "dismissed", title, entry.foe, true);
                break;
            case WarHonorsRules.Jailed:
                Disarm(person);
                GentrySystem.ForfeitPeerage(person.Identity);
                EmpireLawSystem.Jail(person.Identity, core, rules.jail_years);
                PersonalTieSystem.MakeRivals(person, ruler, PersonalTieSystem.CauseDismissed);
                Tell(core, person, ruler, "jailed", title, entry.foe, true);
                break;
            default:
                Tell(core, person, ruler, "executed", title, entry.foe, true);
                CorpsSystem.LoseGeneral(person);
                GentrySystem.ForfeitPeerage(person.Identity);
                FactionPeople.Execute(person, string.Format(LM.Get("death_cause_defeat"), entry.foe), ruler);
                break;
        }
        LogService.LogInfo($"{Tag} {core.GetKingdomName()} 败于 {entry.foe}：{person.Name} 过{honor.fault:0}功{merit:0}净{net:0}，罚到{sentence}");
        return true;
    }

    // 夺去兵权、官职，几年不用
    private static void Disarm(PersonView person)
    {
        CorpsSystem.LoseGeneral(person);
        FactionPeople.Dismiss(person);
        if (person.Identity != null) person.Identity.command_barred_until = World.world.getCurWorldTime() + Rules.bar_years * (double)WorldPace.YearSeconds;
    }

    // 以驻地起兵(同功高震主的拥兵自立，见 ThroneSuspicion.Secede)；驻地是都城、不许自立的做不到
    private static bool Flee(Kingdom core, PersonView person, CorpsData corps, string foe)
    {
        City seat = CorpsSystem.Home(corps);
        Kingdom kingdom = seat?.kingdom;
        if (kingdom?.data == null || kingdom.id != corps.kingdom_id || seat == kingdom.capital || SecessionGate.Forbids("败将畏罪起兵", person.Name) ||
            !RebellionSystem.CanAttempt(kingdom)) return false;
        string name = person.Name;
        Kingdom rebel = ThroneSuspicion.Secede(person, corps, seat, kingdom);
        if (rebel == null) return false;
        PersonView king = rebel.RulerPerson() is { Exists: true } lord ? lord : person;
        string text = string.Format(LM.Get("war_guilt_rebel_history"), name, foe, seat.GetCityName());
        Report(core, text, king);
        TranslateHelper.LogEventMessage(text, rebel);
        king.Note(text, major: true);
        return true;
    }

    #endregion

    private static string Title(Kingdom core, WarHonorCase entry, WarHonor honor)
    {
        if (honor.supreme && !string.IsNullOrEmpty(entry.supreme_title)) return LM.Get(entry.supreme_title);
        return LM.Get(honor.marshal ? WarCommandSystem.MarshalTitle(core, false) : "corps_tip_general");
    }

    // 问罪记进本人生平；夺职以上的进国史
    private static void Tell(Kingdom core, PersonView person, PersonView ruler, string kind, string title, string foe, bool history)
    {
        FactionPeople.Bio(person, string.Format(LM.Get("personal_history_guilt_" + kind), title, foe), ruler);
        if (history) Report(core, string.Format(LM.Get("war_guilt_history_" + kind), core.GetKingdomName(), title, person.Name, foe), person);
        else FrontSystem.Log(core, string.Format(LM.Get("war_guilt_history_" + kind), core.GetKingdomName(), title, person.Name, foe));
    }

    private static void Report(Kingdom core, string text, PersonView person)
    {
        if (core.GetEmpire() is Empire empire && !empire.isRekt()) EventRecorder.Record(empire, text, person, core);
        else EventRecorder.Record(core, text, person);
    }
}
