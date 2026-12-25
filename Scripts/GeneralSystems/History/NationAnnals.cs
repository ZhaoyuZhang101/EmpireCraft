using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 国史里的一件事
public sealed class AnnalsEvent
{
    // 在国史时间轴上的位置(开国为 0，单位年)
    public float At;
    // 分节用的纪年(咸运五年)、月份；剧本前史没有月份
    public string Era = "", Month = "";
    public string Text = "";
    public string Kind = NationAnnals.Person;
    public List<string> Gained = new(), Lost = new();
    public long ActorId = -1L;
    // 世界时间；剧本前史没有
    public double Time = -1d;
}

// 国史里的一位君主(共和国的一任元首)
public sealed class AnnalsReign
{
    public string Name = "", Title = "", Posthumous = "", Relation = "", Era = "", Dynasty = "";
    // 不是正常相承(废立、兵变、篡位……)
    public bool Flagged;
    public bool Current;
    // 时间轴上的起止(年)
    public float From, To;
    public int Years;
    // 国史上的第几年到第几年
    public int FirstYear => (int)(From + 0.0001f) + 1;
    public int LastYear => (int)(To + 0.0001f) + 1;
    // 开国之君称帝以前当了几年王；没有为 0
    public int KingYears;
    // 史官文稿按它存取，算法不能改，改了写过的本传就找不着(见 ScribeSources.KeyOf)
    public int Slot;
    public PersonalClanIdentity Identity;
    public PersonView Person;
    // 城数：-1 没有记录
    public int StartCities = -1, EndCities = -1;
    // 胜负、民变：-1 没有记录
    public int Won = -1, Lost = -1, Rebellions = -1;
    public FlagEntry Flag;
    // 帝国史册里的原条目(别处点某一朝进来时按它认)；王国为空
    public EmpireCraftHistory Record;
    public readonly List<AnnalsEvent> Events = new();
    // 一生功过，一条一条的分(定庙号谥号的依据，见 PosthumousRules)；没有在位统计的为空
    public List<PosthumousMerit> Merits = new();
    public ReignFacts Facts;
}

// 一国的国史(用户 2026-12-13 "君主世系改成国家历史吧""王国的也要")：帝国、王国、已亡的帝国归纳成同一份，
// 历代君主首尾相接排成一条时间轴，各带城数起止、战绩、在位记事。界面见 UI/Shell/Pages/AnnalsPage。
//   · 帝国与已亡帝国照史册(EmpireCraftHistory)；王国没有史册，照原版记的历任国君与编年(WorldChronicle)；
//   · 王国的历年城数由 YearlyMarks 每年记一笔(没变不记)，以前的不知道，画平
public sealed class NationAnnals
{
    public const string Throne = "throne", War = "war", Land = "land", Diplomacy = "dipl", Institution = "inst", Person = "person";
    public static readonly string[] Kinds = { Throne, War, Land, Diplomacy, Institution, Person };

    public string Name = "";
    public Kingdom Kingdom;
    public FallenEmpireRecord Fallen;
    // 哪个帝国的；王国为 -1
    public long EmpireId = -1L;
    public readonly List<AnnalsReign> Reigns = new();
    // 城数曲线(时间轴位置、城数)，按先后
    public readonly List<(float at, int cities)> Cities = new();
    // 国史从头到尾几年(历朝合计)
    public int Years;
    // 本朝国祚，与外面各处同一个数(见 RealmAge)
    public int Age;
    // 称帝以前做了几年王国；没有为 0
    public int KingdomYears;
    public int Peak => Cities.Count == 0 ? 0 : Cities.Max(point => point.cities);
    public int Dynasties => Reigns.Select(reign => reign.Dynasty).Distinct().Count();

    private static double YearTime => WorldPace.MonthSeconds * 12d;

    // ───────── 取一国的 ─────────
    public static NationAnnals Of(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return null;
        Empire empire = kingdom.GetEmpire();
        return empire != null && !empire.isRekt() && empire.CoreKingdom == kingdom ? Of(empire) : FromKingdom(kingdom);
    }

    public static NationAnnals Of(Empire empire)
    {
        if (empire?.data == null) return null;
        var annals = new NationAnnals { EmpireId = empire.data.id, Kingdom = empire.CoreKingdom, Name = empire.GetEmpireFullName() };
        var reigns = new List<EmpireCraftHistory>();
        foreach (EmpireCraftHistory reign in (empire.data.history ?? new List<EmpireCraftHistory>()).Concat(new[] { empire.data.currentHistory }))
            if (reign != null && !string.IsNullOrEmpty(reign.emperor) && !reigns.Contains(reign)) reigns.Add(reign);
        annals.Fill(reigns, empire);
        return annals;
    }

    public static NationAnnals Of(FallenEmpireRecord record)
    {
        if (record == null) return null;
        // 旧档里已亡的帝国还留在管理器里的，照帝国
        Empire legacy = ModClass.EMPIRE_MANAGER?.get(record.id);
        if (legacy?.data != null) return Of(legacy);
        var annals = new NationAnnals { EmpireId = record.id, Fallen = record, Name = record.name ?? "" };
        annals.Fill(FallenEmpireRecords.Histories(record).Where(reign => !string.IsNullOrEmpty(reign.emperor)).ToList(), null);
        return annals;
    }

    // ───────── 史册 → 国史 ─────────
    private void Fill(List<EmpireCraftHistory> records, Empire empire)
    {
        List<PersonalClanIdentity> people = Match(records);
        ReignSpan[] spans = empire != null ? RealmAge.Spans(empire, records) : RealmAge.Spans(Fallen, records);
        _origin = spans.Length > 0 ? spans[0].From : World.world.getCurWorldTime();
        int slot = 0;
        int cities = -1;
        List<string> held = null;
        for (int i = 0; i < records.Count; i++)
        {
            EmpireCraftHistory record = records[i], before = i > 0 ? records[i - 1] : null;
            bool current = empire != null && record == empire.data.currentHistory;
            var reign = new AnnalsReign
            {
                Name = record.emperor, Title = TitleOf(record, current, i, empire), Posthumous = PosthumousOf(record, empire),
                Era = record.is_republic ? "" : record.year_name ?? "", Dynasty = DynastyOf(record), Current = current, Record = record,
                Relation = RelationOf(i > 0 ? people[i - 1] : null, people[i], record, before),
                Flagged = !string.IsNullOrEmpty(record.succession_note),
                From = Axis(spans[i].From), To = Axis(spans[i].To), Years = spans[i].Years, Slot = slot, Identity = people[i],
                Person = people[i] != null ? PersonView.Of(people[i]) : Empire.ReignView(record)
            };
            // 旧档、剧本前史没有生平统计(起始城数也没有)：不写战绩
            if (record.start_cities >= 0)
            {
                reign.Won = record.wars_won;
                reign.Lost = record.wars_lost;
                reign.Rebellions = record.rebellions;
            }
            reign.StartCities = record.start_cities >= 0 ? record.start_cities
                : record.initial_cities is { Count: > 0 } ? record.initial_cities.Count : cities;
            if (reign.StartCities >= 0) Cities.Add((reign.From, reign.StartCities));
            bool Scripted(EmpireCraftHistory page) => page?.descriptions != null && page.descriptions.Any(item => item is { timestamp: < 0d });
            Tell(reign, record, ref held, Scripted(record) || Scripted(before) && before.empire_name == record.empire_name);
            Weigh(reign, record, empire);
            int last = Cities.Count > 0 ? Cities[Cities.Count - 1].cities : -1;
            reign.EndCities = current ? empire.cities_list.Count : record.end_cities >= 0 ? record.end_cities : last;
            if (reign.EndCities >= 0) Cities.Add((reign.To, reign.EndCities));
            cities = reign.EndCities;
            Reigns.Add(reign);
            slot += Math.Max(1, current ? empire.GetEmperorYear() : record.total_time);
        }
        double end = Fallen == null ? World.world.getCurWorldTime() : Fallen.fallen_at >= 0d ? Fallen.fallen_at : spans.Length > 0 ? spans[spans.Length - 1].To : _origin;
        Years = ReignClock.Count(_origin, end);
        Age = empire != null ? RealmAge.Years(empire) : Fallen is { years: > 0 } ? Fallen.years : Years;
        if (empire != null && Reigns.Count > 0) (KingdomYears, Reigns[0].KingYears) = RealmAge.Before(empire);
        HangFlags(Fallen != null ? Fallen.flags : Safe(() => KingdomFlagSystem.History(Kingdom)));
    }

    // 各位君主在族谱里是谁：先按记着的身份、单位编号认，再按名字(重名的不认)
    private static List<PersonalClanIdentity> Match(List<EmpireCraftHistory> records)
    {
        List<PersonalClanIdentity> people = records.Select(Empire.ReignPerson).ToList();
        var missing = new HashSet<string>(records.Where((_, i) => people[i] == null).Select(record => record.emperor));
        if (missing.Count == 0) return people;
        var byName = new Dictionary<string, PersonalClanIdentity>();
        foreach (PersonalClanIdentity identity in SpecificClanManager._globalPersonLookup.Values)
            if (identity?.name != null && missing.Contains(identity.name))
                byName[identity.name] = byName.ContainsKey(identity.name) ? null : identity;
        for (int i = 0; i < people.Count; i++)
            if (people[i] == null && byName.TryGetValue(records[i].emperor, out PersonalClanIdentity found)) people[i] = found;
        return people;
    }

    // 在位记事：正文、分节的纪年、类别、这一条前后得失的城；顺带把城数记进曲线
    // before：剧本里开局前就在位，或接的是剧本里的前代(见 HistoryTwins.Fold)
    private void Tell(AnnalsReign reign, EmpireCraftHistory record, ref List<string> held, bool before)
    {
        // 剧本写的前史(没有时刻)排在开局后的前头
        List<HistoryDescription> told = (record.descriptions ?? new List<HistoryDescription>()).Where(item => item != null)
            .OrderBy(item => item.timestamp >= 0d).ToList();
        var lines = told.Select(item => (item.timestamp, TerminalIntel.Strip(item.description ?? "").Trim())).ToList();
        int[] into = Twins.Fold(lines, before, Enthroned(told));
        var entries = new AnnalsEvent[told.Count];
        if (record.initial_cities is { Count: > 0 }) held = record.initial_cities;
        int untimed = told.Count(item => item.timestamp < 0d);
        // 剧本前史匀在开局以前那一段
        float opening = untimed < told.Count ? Math.Max(reign.From, Math.Min(reign.To, Axis(told[untimed].timestamp))) : reign.To;
        for (int i = 0; i < told.Count; i++)
        {
            HistoryDescription item = told[i];
            string text = lines[i].Item2;
            var entry = new AnnalsEvent
            {
                Text = text, ActorId = item.actor_id, Time = item.timestamp, Era = TerminalIntel.Strip(item.time ?? "").Trim(), Month = MonthOf(item.timestamp),
                // 有时刻的按时刻；剧本前史按条数匀开
                At = item.timestamp >= 0d ? Math.Max(reign.From, Math.Min(reign.To, Axis(item.timestamp)))
                    : reign.From + (opening - reign.From) * i / Math.Max(1, untimed)
            };
            if (item.cities is { Count: > 0 })
            {
                if (held != null)
                {
                    entry.Gained = item.cities.Except(held).ToList();
                    entry.Lost = held.Except(item.cities).ToList();
                }
                held = item.cities;
                if (Cities.Count == 0 || Cities[Cities.Count - 1].at <= entry.At) Cities.Add((entry.At, item.cities.Count));
            }
            entry.Kind = KindOf(item.kind, text, entry.Gained.Count + entry.Lost.Count > 0);
            entries[i] = entry;
        }
        // 并掉的那几条，城池得失归到留下的那条
        for (int i = 0; i < told.Count; i++)
            if (into[i] >= 0 && into[i] != i)
            {
                entries[into[i]].Gained.AddRange(entries[i].Gained.Except(entries[into[i]].Gained).ToList());
                entries[into[i]].Lost.AddRange(entries[i].Lost.Except(entries[into[i]].Lost).ToList());
            }
        for (int i = 0; i < told.Count; i++)
            if (into[i] == i && (entries[i].Text.Length > 0 || entries[i].Gained.Count + entries[i].Lost.Count > 0)) reign.Events.Add(entries[i]);
    }

    // 剧本前史里已经写了这一位即位
    public static bool Enthroned(IEnumerable<HistoryDescription> told) => told.Any(item => item is { timestamp: < 0d } && item.description != null &&
        Accessions.Any(word => item.description.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0));

    private static readonly string[] Accessions =
        { "即位", "即皇帝位", "登基", "称帝", "稱帝", "称王", "稱王", "继位", "繼位", "嗣位", "受禅", "受禪", "throne", "crowned", "proclaim", "accede", "succeed" };

    // 同一件事的几种说法并成一条(句式随语言，换了语言重认)
    private static HistoryTwins _twins;
    private static string _twinsLanguage;

    public static HistoryTwins Twins
    {
        get
        {
            string language = LocalizedTextManager.instance?.language ?? "";
            if (_twins == null || _twinsLanguage != language) _twins = new HistoryTwins(key => LM.Has(key) ? LM.Get(key) : "");
            _twinsLanguage = language;
            return _twins;
        }
    }

    // ───────── 功过 ─────────
    private static void Weigh(AnnalsReign reign, EmpireCraftHistory record, Empire empire)
    {
        // 共和国元首不定谥；剧本前史、旧档没有在位统计的称不了
        if (record.is_republic || record.start_cities < 0) return;
        // 在位的按眼下的算
        EmpireCraftHistory page = reign.Current ? PosthumousNameGenerator.Living(empire) ?? record : record;
        reign.Facts = PosthumousNameGenerator.Facts(empire, page);
        // 已亡的帝国没有实体可问谁是开国之君，按史册上的标记
        if (empire == null) reign.Facts.Founder = record.is_first;
        reign.Merits = PosthumousRules.Config.Weigh(reign.Facts);
    }

    // ───────── 王国 ─────────
    private static NationAnnals FromKingdom(Kingdom kingdom)
    {
        var annals = new NationAnnals { Kingdom = kingdom, Name = kingdom.GetKingdomFullName() };
        double now = World.world.getCurWorldTime();
        PersonView ruler = kingdom.RulerPerson();
        var past = new List<(long id, string name, double from, double to, PersonalClanIdentity person)>();
        foreach (LeaderEntry entry in kingdom.data.past_rulers ?? new List<LeaderEntry>())
        {
            if (entry == null || entry.timestamp_ago < 0d) continue;
            PersonalClanIdentity person = SpecificClanManager.PersonByActorId(entry.id);
            // 落成换了编号会再记一条：同一个人接着在位的并作一条
            if (past.Count > 0 && (past[past.Count - 1].id == entry.id || person != null && past[past.Count - 1].person == person)) continue;
            past.Add((entry.id, entry.name ?? person?.name ?? "", entry.timestamp_ago, entry.timestamp_end, person));
        }
        bool Same((long id, string name, double from, double to, PersonalClanIdentity person) found) =>
            found.id == ruler.Id || found.person != null && found.person == ruler.Identity;
        if (ruler.Alive && (past.Count == 0 || !Same(past[past.Count - 1])))
            past.Add((ruler.Id, ruler.Name, kingdom.data.timestamp_king_rule >= 0d ? kingdom.data.timestamp_king_rule : now, -1d, ruler.Identity));
        if (past.Count == 0) return annals;

        double origin = annals._origin = past[0].from;
        float Axis(double time) => annals.Axis(time);
        string dynasty = null;
        for (int i = 0; i < past.Count; i++)
        {
            (long id, string name, double from, double to, PersonalClanIdentity person) = past[i];
            bool current = i == past.Count - 1 && ruler.Alive && Same(past[i]);
            double end = current ? now : i + 1 < past.Count ? past[i + 1].from : to > from ? to : now;
            PersonalClanIdentity before = i > 0 ? past[i - 1].person : null;
            bool other = before != null && person != null && before.specific_clan_id != person.specific_clan_id &&
                         !SpecificClanManager.SameLineage(person._specificClan, before._specificClan);
            if (dynasty == null || other) dynasty = person?._specificClan?.name ?? annals.Name;
            string title = current ? LM.Get("annals_reigning_king")
                : !string.IsNullOrWhiteSpace(person?.posthumous_name) ? person.posthumous_name
                : string.Format(LM.Get("annals_king_n"), LineageTree.Numeral(i + 1));
            annals.Reigns.Add(new AnnalsReign
            {
                Name = name, Title = title, Dynasty = dynasty, Current = current, From = Axis(from), To = Math.Max(Axis(end), Axis(from) + 0.2f),
                Years = ReignClock.Count(from, end), Slot = (int)Math.Round(Axis(from)), Identity = person,
                Person = person != null ? PersonView.Of(person) : PersonView.Of(id, -1L),
                Relation = i == 0 ? LM.Get("annals_first_king") : other ? LM.Get("lineage_rel_other_clan") : LineageTree.KinTerm(before, person)
            });
        }
        annals.Years = ReignClock.Count(origin, now);
        annals.Age = RealmAge.Years(kingdom);

        // 城数：记过的变动；头一笔以前不知道，画平
        List<CityMark> marks = (kingdom.GetOrCreate().city_marks ?? new List<CityMark>()).Where(mark => mark != null && mark.at >= origin).ToList();
        int today = kingdom.countCities();
        float known = marks.Count > 0 ? Axis(marks[0].at) : Axis(now);
        annals.Cities.Add((0f, marks.Count > 0 ? marks[0].n : today));
        foreach (CityMark mark in marks) annals.Cities.Add((Axis(mark.at), mark.n));
        annals.Cities.Add((Math.Max(Axis(now), annals.Reigns[annals.Reigns.Count - 1].To), today));
        foreach (AnnalsReign reign in annals.Reigns)
        {
            // 这一位在位时还没开始记的，不写城数
            if (known <= reign.From + 1.5f) reign.StartCities = annals.CitiesAt(reign.From);
            if (known <= reign.To || reign.Current) reign.EndCities = reign.Current ? today : annals.CitiesAt(reign.To);
        }

        long realm = kingdom.getID();
        List<ChronicleEntry> chronicle = WorldChronicle.Entries.Where(entry => entry != null && entry.kingdom == realm && entry.t >= origin).ToList();
        var lines = chronicle.Select(entry => (entry.t, entry.text ?? "")).ToList();
        int[] into = Twins.Fold(lines);
        for (int i = 0; i < chronicle.Count; i++)
        {
            if (into[i] != i) continue;
            ChronicleEntry entry = chronicle[i];
            float at = Axis(entry.t);
            AnnalsReign reign = annals.Reigns.LastOrDefault(found => found.From <= at + 0.001f);
            reign?.Events.Add(new AnnalsEvent
            {
                At = at, Time = entry.t, Text = lines[i].Item2, Era = HistoryDateFormatter.GetYear(entry.t), Month = MonthOf(entry.t), Kind = FromChronicle(entry.kind)
            });
        }
        annals.HangFlags(Safe(() => KingdomFlagSystem.History(kingdom)));
        return annals;
    }

    public int CitiesAt(float at)
    {
        int cities = Cities.Count > 0 ? Cities[0].cities : -1;
        foreach ((float point, int count) in Cities)
        {
            if (point > at + 0.001f) break;
            cities = count;
        }
        return cities;
    }

    // 时间轴的起点是哪一刻(世界时间)
    private double _origin;

    public double TimeAt(float at) => _origin + at * YearTime;

    private float Axis(double time) => (float)Math.Max(0d, (time - _origin) / YearTime);

    // 各位君主在位时挂的旗：按换旗的时刻对时间轴
    private void HangFlags(List<FlagEntry> flags)
    {
        if (flags == null || flags.Count == 0 || Reigns.Count == 0) return;
        foreach (AnnalsReign reign in Reigns)
        {
            // 改朝那一年即位与换旗差几个月：取任内头一年挂上的
            double at = TimeAt(Math.Min(reign.To, reign.From + 1f));
            reign.Flag = flags.LastOrDefault(flag => flag != null && flag.at <= at) ?? flags[0];
        }
    }

    // ───────── 称谓 ─────────
    // 共和国单独算一朝，不与同名的君主国混在一起
    private static string DynastyOf(EmpireCraftHistory record)
    {
        string name = !string.IsNullOrWhiteSpace(record.dynasty_name) ? record.dynasty_name : record.empire_name ?? "";
        return record.is_republic ? "\u0001" + name : name.Length > 0 ? name : record.royal_surname ?? "";
    }

    private static string TitleOf(EmpireCraftHistory record, bool current, int order, Empire empire)
    {
        if (record.is_republic)
            return string.IsNullOrWhiteSpace(record.office_title) ? string.Format(LM.Get("annals_term_n"), LineageTree.Numeral(order + 1)) : record.office_title;
        if (!string.IsNullOrEmpty(record.miaohao_name)) return Temple(record);
        if (record.shihao_name == PosthumousNameGenerator.ScriptedTitle) return PosthumousNameGenerator.ShiTitle(record, empire);
        if (!string.IsNullOrEmpty(record.shihao_name)) return LM.Get(record.shihao_name) + PosthumousNameGenerator.ShiSuffix(record);
        return current ? LM.Get("lineage_reigning") : string.Format(LM.Get("lineage_reign_n"), LineageTree.Numeral(order + 1));
    }

    private static string Temple(EmpireCraftHistory record) =>
        LM.Get(record.miaohao_name) + (string.IsNullOrEmpty(record.miaohao_suffix) ? "" : LM.Get(record.miaohao_suffix));

    // 有庙号又有谥号的写谥号(文皇帝)；只有谥号的已写在称谓上
    private static string PosthumousOf(EmpireCraftHistory record, Empire empire) =>
        record.is_republic || string.IsNullOrEmpty(record.miaohao_name) || string.IsNullOrEmpty(record.shihao_name) ? ""
        : PosthumousNameGenerator.ShiTitle(record, empire);

    // 怎么继的位，对上一位君主说：称谓前写上一位的庙号(高祖第二子)，非正常的后头注明(兵变)
    private static string RelationOf(PersonalClanIdentity previous, PersonalClanIdentity current, EmpireCraftHistory record, EmpireCraftHistory before)
    {
        if (record.is_republic) return "";
        string relation;
        if (record.is_first || before == null) relation = LM.Get("lineage_rel_founder");
        else if (previous == null || current == null) relation = "";
        // 同一世系(分出去的诸王各支)不算易姓
        else if (current.specific_clan_id != previous.specific_clan_id &&
                 !SpecificClanManager.SameLineage(current._specificClan, previous._specificClan)) relation = LM.Get("lineage_rel_other_clan");
        else
        {
            string called = !string.IsNullOrEmpty(before.miaohao_name) ? Temple(before)
                : !string.IsNullOrEmpty(before.shihao_name) && before.shihao_name != PosthumousNameGenerator.ScriptedTitle
                    ? LM.Get(before.shihao_name) + PosthumousNameGenerator.ShiSuffix(before) : "";
            relation = called + LineageTree.KinTerm(previous, current);
            if (!string.IsNullOrWhiteSpace(current.prince_title)) relation += "·" + current.prince_title;
        }
        if (string.IsNullOrEmpty(record.succession_note)) return relation;
        string mark = LM.Get("lineage_note_" + record.succession_note);
        return relation.Length == 0 ? mark : relation + "·" + mark;
    }

    // ───────── 类别 ─────────
    private static string FromChronicle(string kind) => kind switch
    {
        WorldChronicle.War => War,
        WorldChronicle.Throne => Throne,
        WorldChronicle.Realm => Land,
        WorldChronicle.Diplomacy => Diplomacy,
        WorldChronicle.Court or WorldChronicle.Law or WorldChronicle.Faith or WorldChronicle.Culture or WorldChronicle.Economy => Institution,
        _ => Person
    };

    // 旧档、剧本写的没有类别：按字眼认，先到先得；认不出的有城池得失算疆域
    private static readonly (string kind, string[] words)[] Words =
    {
        (Throne, new[]
        {
            "即位", "登基", "称帝", "稱帝", "称王", "稱王", "驾崩", "駕崩", "去世", "退位", "禅", "禪", "篡", "太子", "改元", "庙号", "廟號", "谥", "諡",
            "throne", "crowned", "emperor died", "abdicat", "heir"
        }),
        (War, new[] { "伐", "攻", "征", "战", "戰", "叛", "起兵", "寇", "围", "圍", "war", "attack", "battle", "rebel" }),
        (Diplomacy, new[] { "盟", "朝贡", "朝貢", "称臣", "稱臣", "遣使", "和亲", "和親", "互市", "册封", "冊封", "alliance", "tribut", "vassal" }),
        (Land, new[] { "迁都", "遷都", "建都", "定都", "割", "收复", "收復", "capital", "city", "cities" }),
        (Institution, new[] { "变法", "變法", "律", "官", "税", "稅", "学", "學", "law", "reform", "institution" })
    };

    private static string KindOf(string kind, string text, bool moved)
    {
        if (!string.IsNullOrEmpty(kind) && kind != WorldChronicle.Other) return FromChronicle(kind);
        foreach ((string found, string[] words) in Words)
            if (words.Any(word => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)) return found;
        return moved ? Land : Person;
    }

    // ───────── 王国历年城数 ─────────
    private const int MarkCap = 240;
    private static double _lastMark = -1d;
    private static object _markWorld;

    // 每年一遍：城数与上次记的不同才记一笔(只数个数)
    public static void YearlyMarks()
    {
        if (World.world?.kingdoms == null || ModClass.IS_CLEAR) return;
        double now = World.world.getCurWorldTime();
        if (ReferenceEquals(_markWorld, World.world) && now >= _lastMark && now - _lastMark < YearTime) return;
        _markWorld = World.world;
        _lastMark = now;
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt() || !kingdom.isCiv()) continue;
            int count = kingdom.countCities();
            KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
            List<CityMark> marks = data.city_marks ??= new List<CityMark>();
            if (marks.Count > 0 && marks[marks.Count - 1].n == count) continue;
            marks.Add(new CityMark { at = now, n = count });
            // 满了，前一半隔一笔去一笔，早年的粗一些
            if (marks.Count > MarkCap)
                for (int i = MarkCap / 2; i > 0; i -= 2) marks.RemoveAt(i);
        }
    }

    // ───────── 小工具 ─────────
    private static string MonthOf(double time)
    {
        if (time < 0d) return "";
        int month = (int)(time % YearTime / WorldPace.MonthSeconds) + 1;
        return string.Format(LM.Get("annals_month"), Math.Max(1, Math.Min(12, month)));
    }

    private static T Safe<T>(Func<T> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception)
        {
            return null;
        }
    }
}
