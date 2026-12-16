using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using System;
using System.Collections.Generic;
using System.Linq;

namespace EmpireCraft.Scripts.HelperFunc
{
    // 庙号、谥号的用字：先帝归哪一类、立不立庙由 PosthumousRules 按一生功过定(数值与字表在 PosthumousRules.json)，
    // 这里把帝王纪整理成一生的要点(Facts)、按类取字(Decide)、写回帝王纪(Assign)。
    // 朝臣拟谥与今上改动、追尊父祖、给先帝改谥见 PosthumousCourt。
    // 用字是本地化键(rule_miaohaoprefixes_* / rule_shihao_*，双字谥是 rule_shihao_<甲>_<乙>，见 Locales/Cultures 下的两个 csv)，
    // 同一朝代内尽量不重复。
    public static class PosthumousNameGenerator
    {
        public const string SuffixZu = "miaohaosuffixes_zu";
        public const string SuffixZong = "miaohaosuffixes_zong";

        private static readonly Dictionary<string, string> MiaoKeys = new()
        {
            ["高"] = "gao", ["太"] = "tai", ["世"] = "shi", ["中"] = "zhong", ["文"] = "wen", ["武"] = "wu",
            ["宣"] = "xuan", ["仁"] = "ren", ["圣"] = "sheng", ["康"] = "kang", ["景"] = "jing", ["昭"] = "zhao",
            ["英"] = "ying", ["神"] = "shen", ["宪"] = "xian", ["肃"] = "su", ["成"] = "cheng", ["穆"] = "mu",
            ["懿"] = "yi", ["德"] = "de", ["宁"] = "ning", ["顺"] = "shun", ["睿"] = "rui", ["定"] = "ding",
            ["庆"] = "qing", ["嘉"] = "jia", ["孝"] = "xiao", ["明"] = "ming", ["徽"] = "hui", ["哲"] = "zhe",
            ["熙"] = "xi", ["章"] = "zhang", ["和"] = "he", ["平"] = "ping", ["显"] = "xian2", ["隆"] = "long",
            ["敬"] = "jing2", ["襄"] = "xiang", ["惠"] = "hui2", ["简"] = "jian", ["安"] = "an", ["光"] = "guang",
            ["元"] = "yuan", ["贞"] = "zhen", ["永"] = "yong", ["恭"] = "gong", ["熹"] = "xi3", ["理"] = "li",
            ["真"] = "zhen2", ["度"] = "du", ["钦"] = "qin", ["僖"] = "xi4", ["烈"] = "lie"
        };

        private static readonly Dictionary<string, string> ShiKeys = new()
        {
            ["武"] = "wu", ["文"] = "wen", ["桓"] = "huan", ["威"] = "wei", ["烈"] = "lie", ["庄"] = "zhuang",
            ["景"] = "jing", ["康"] = "kang", ["仁"] = "ren", ["孝"] = "xiao", ["明"] = "ming", ["宣"] = "xuan",
            ["光"] = "guang", ["昭"] = "zhao", ["恭"] = "gong", ["惠"] = "hui", ["顺"] = "shun", ["安"] = "an",
            ["穆"] = "mu", ["简"] = "jian", ["懿"] = "yi", ["成"] = "cheng", ["献"] = "xian", ["末"] = "mo",
            ["哀"] = "ai", ["思"] = "si", ["愍"] = "min", ["殇"] = "shang", ["冲"] = "chong", ["悼"] = "dao",
            ["怀"] = "huai", ["炀"] = "yang", ["幽"] = "you", ["灵"] = "ling", ["厉"] = "li", ["荒"] = "huang",
            ["戾"] = "li2", ["章"] = "zhang", ["和"] = "he", ["平"] = "ping", ["襄"] = "xiang", ["定"] = "ding",
            ["贞"] = "zhen", ["敬"] = "jing2", ["德"] = "de", ["显"] = "xian2", ["元"] = "yuan", ["肃"] = "su",
            ["宁"] = "ning", ["僖"] = "xi", ["高"] = "gao", ["圣"] = "sheng", ["神"] = "shen"
        };

        // 递补用字：某一类的候选在本朝都用过了，就从同一基调里挑本朝没用过的字(一朝之内庙号、谥号尽量不重复)
        // 庙号：除"高""太"(开国、二世专用)外都可递补
        private static readonly string[] MiaoFallback = MiaoKeysExceptFounders();
        private static readonly string[] GoodShi =
            { "武", "文", "桓", "威", "烈", "庄", "景", "康", "仁", "孝", "明", "宣", "光", "昭", "章", "和", "襄", "定", "贞", "敬", "德", "显", "元", "肃" };
        private static readonly string[] SteadyShi = { "恭", "惠", "顺", "安", "穆", "简", "懿", "成", "平", "宁", "僖" };
        private static readonly string[] BadShi = { "炀", "幽", "灵", "厉", "荒", "戾" };
        private static readonly string[] SadShi = { "哀", "思", "愍", "殇", "冲", "悼", "怀", "献", "末" };

        private static string[] MiaoKeysExceptFounders() =>
            new[] { "世", "中", "文", "武", "宣", "仁", "圣", "康", "景", "昭", "英", "神", "宪", "肃", "成", "穆", "懿", "德",
                "宁", "顺", "睿", "定", "庆", "嘉", "孝", "明", "徽", "哲", "熙", "章", "和", "平", "显", "隆", "敬", "襄", "惠",
                "简", "安", "光", "元", "贞", "永", "恭" };

        // 按首选字的基调取递补字：美谥先美后平、平谥先平后美、恶谥先恶后哀、哀谥先哀后恶
        private static string[] ShiFallback(string[] chars)
        {
            string first = chars.FirstOrDefault() ?? "";
            if (BadShi.Contains(first)) return BadShi.Concat(SadShi).ToArray();
            if (SadShi.Contains(first)) return SadShi.Concat(BadShi).ToArray();
            if (SteadyShi.Contains(first)) return SteadyShi.Concat(GoodShi).ToArray();
            return GoodShi.Concat(SteadyShi).ToArray();
        }

        private static readonly Random _rng = new();

        public sealed class Result
        {
            public string miao = "";
            public string miao_suffix = "";
            public string shi = "";
            public string reason = "";
            public int tone;
            // 朝臣原拟的谥、被改的由头(见 PosthumousCourt.Debate)；照准的为空
            public string draft = "";
            public string lean = "";
            public bool HasTemple => !string.IsNullOrEmpty(miao);
        }

        // 把一页帝王纪整理成一生的要点。reign 也可以是没进史书的草稿(终端预拟)
        public static GeneralSystems.ReignFacts Facts(Empire empire, EmpireCraftHistory reign)
        {
            List<EmpireCraftHistory> history = empire?.data?.history ?? new List<EmpireCraftHistory>();
            int index = history.IndexOf(reign);
            EmpireCraftHistory next = index < 0 ? null : index + 1 < history.Count ? history[index + 1] : empire.data.currentHistory;
            bool newHouse = next != null && !next.is_republic && !string.IsNullOrEmpty(next.royal_surname) &&
                            !string.IsNullOrEmpty(reign.royal_surname) && next.royal_surname != reign.royal_surname;
            bool seized = next != null && GeneralSystems.PosthumousCourt.Seized(next.succession_note);
            // 旧档里亡国那一页没收尾(没有身后城数)，接着的是别家：也是末代
            bool last = reign.ended_dynasty || newHouse && reign.start_cities >= 0 && reign.end_cities < 0;
            bool founder = empire != null && empire.IsFoundingEmperorHistory(reign);
            return new GeneralSystems.ReignFacts
            {
                Years = reign.total_time, Age = reign.age_at_end,
                Start = reign.start_cities, Max = reign.max_cities, End = reign.end_cities,
                StartMandate = reign.start_mandate, EndMandate = reign.end_mandate,
                Won = reign.wars_won, Lost = reign.wars_lost, Rebellions = reign.rebellions, RebellionsLost = reign.rebellions_lost,
                Faults = reign.diary_faults, Grade = reign.ruler_grade ?? "", Controlled = reign.was_controlled,
                Restorer = reign.restorer, Killed = reign.ended_killed, Founder = founder,
                Revived = founder && Revives(history, index, reign), Second = IsSecondOfDynasty(empire, reign),
                Last = last, Abdicated = last && reign.ended_alive && seized,
                // 在世离位未必是失位(内禅)；旧档还把寿终的也记成了在世离位。看下一位是不是夺来的
                Deposed = !last && reign.ended_alive && seized,
                Era = empire?.CoreKingdom == null ? 0 : GeneralSystems.EmpireLaw.EmpireLawSystem.GetEraTier(empire.CoreKingdom)
            };
        }

        // 在位之君照眼下的统计写一页草稿(预拟谥号、看功过用，不进史书)
        public static EmpireCraftHistory Living(Empire empire)
        {
            EmpireCraftHistory reign = empire?.data?.currentHistory;
            if (reign == null) return null;
            GeneralSystems.PersonView ruler = empire.EmperorPerson;
            int cities = empire.countCities();
            return new EmpireCraftHistory
            {
                id = reign.id, identity_id = reign.identity_id, emperor = reign.emperor, dynasty_name = reign.dynasty_name,
                royal_surname = reign.royal_surname, empire_name = reign.empire_name, is_first = reign.is_first, succession_note = reign.succession_note,
                total_time = Date.getYearsSince(empire.data.newEmperor_timestamp), start_cities = reign.start_cities,
                max_cities = Math.Max(reign.max_cities, cities), end_cities = cities,
                start_mandate = reign.start_mandate, end_mandate = empire.Mandate, wars_won = reign.wars_won,
                wars_lost = reign.wars_lost, rebellions = reign.rebellions, rebellions_lost = reign.rebellions_lost, diary_faults = reign.diary_faults,
                age_at_end = ruler.Exists ? ruler.Age : -1,
                restorer = ruler.Exists && (ruler.HasTrait(GeneralSystems.RulerTraitSystem.Restorer) || ruler.HasTrait(GeneralSystems.RulerTraitSystem.GreatRestorer)),
                ruler_grade = ruler.Exists ? GeneralSystems.RulerQualitySystem.Of(ruler).ToString() : "",
                was_controlled = reign.was_controlled || empire.data.is_been_controlled
            };
        }

        // 开国之君是光复旧国号的：宗室起兵复国，或本家先前亡过、隔了别家又立起来
        private static bool Revives(List<EmpireCraftHistory> history, int index, EmpireCraftHistory reign)
        {
            if (reign.succession_note == GeneralSystems.PrinceStruggleSystem.NoteRestoration) return true;
            if (string.IsNullOrEmpty(reign.royal_surname)) return false;
            bool other = false;
            for (int i = (index < 0 ? history.Count : index) - 1; i >= 0; i--)
            {
                EmpireCraftHistory past = history[i];
                if (past == null || past.is_republic) continue;
                if (past.royal_surname != reign.royal_surname) other = true;
                else if (other && past.empire_name == reign.empire_name) return true;
            }
            return false;
        }

        // lean：谥议时的偏向(见 PosthumousCourt)，0 为按功过直书
        public static Result Decide(Empire empire, EmpireCraftHistory reign, int lean = 0)
        {
            List<EmpireCraftHistory> dynasty = (empire?.data?.history ?? new List<EmpireCraftHistory>())
                .Where(other => other != null && other != reign && !other.is_republic &&
                                other.dynasty_name == reign.dynasty_name && other.royal_surname == reign.royal_surname)
                .ToList();
            var usedMiao = new HashSet<string>(dynasty.Where(other => !string.IsNullOrEmpty(other.miaohao_name))
                .Select(other => LM.Get(other.miaohao_name)));
            var usedShi = new HashSet<string>(dynasty.Where(other => !string.IsNullOrEmpty(other.shihao_name))
                .Select(other => LM.Get(other.shihao_name)));

            GeneralSystems.PosthumousRules rules = GeneralSystems.PosthumousRules.Config;
            GeneralSystems.PosthumousVerdict verdict = rules.Judge(Facts(empire, reign), lean);
            GeneralSystems.PosthumousCategory category = rules.Category(verdict.Category);
            var result = new Result { reason = "posthumous_reason_" + verdict.Category, tone = verdict.Tone };
            string[] temple = category.temple.Where(MiaoKeys.ContainsKey).ToArray();
            if (verdict.Temple && temple.Length > 0)
            {
                bool zu = verdict.Zu;
                // 称祖的"高""太""世""烈"本朝只有一位：已经有了就改称宗
                if (zu && temple.All(c => usedMiao.Contains(LM.Get("rule_miaohaoprefixes_" + MiaoKeys[c]))) && !empire.IsFoundingEmperorHistory(reign))
                {
                    zu = false;
                    string[] lesser = rules.Category("conqueror").temple.Where(MiaoKeys.ContainsKey).ToArray();
                    if (lesser.Length > 0) temple = lesser;
                }
                result.miao = Pick("rule_miaohaoprefixes_", MiaoKeys, temple, usedMiao, zu ? null : MiaoFallback);
                result.miao_suffix = zu ? SuffixZu : SuffixZong;
            }
            result.shi = PickShi(category, usedShi, verdict.Pair);
            return result;
        }

        // 功德突出的先取双字；平常先取单字，这一类的单字本朝都用过了改取双字，再没有才从同一口气的字里递补
        private static string PickShi(GeneralSystems.PosthumousCategory category, HashSet<string> used, bool pairFirst)
        {
            string[] single = category.shi.Where(ShiKeys.ContainsKey).ToArray();
            if (single.Length == 0) single = new[] { "恭" };
            List<string> pairs = category.pairs.Select(PairKey).Where(key => key != null && !used.Contains(LM.Get(key))).Take(3).ToList();
            bool spent = single.All(c => used.Contains(LM.Get("rule_shihao_" + ShiKeys[c])));
            if (pairs.Count > 0 && (pairFirst || spent)) return pairs[_rng.Next(pairs.Count)];
            return Pick("rule_shihao_", ShiKeys, single, used, ShiFallback(single));
        }

        private static string PairKey(string pair) =>
            pair is { Length: 2 } && ShiKeys.TryGetValue(pair.Substring(0, 1), out string first) && ShiKeys.TryGetValue(pair.Substring(1, 1), out string second) &&
            LM.Has($"rule_shihao_{first}_{second}") ? $"rule_shihao_{first}_{second}" : null;

        // 单个谥字的语言键(追尊父祖用)，字表里没有的返回空
        public static string ShiKey(string character) =>
            character != null && ShiKeys.TryGetValue(character, out string key) ? "rule_shihao_" + key : null;

        // 定下的庙号谥号写进帝王纪。本朝施行"增广尊谥"后(或帝国设置开了长谥号)，有庙号的先帝得明式长谥
        public static void Assign(Empire empire, EmpireCraftHistory reign, Result names)
        {
            reign.shihao_name = names.shi;
            reign.miaohao_name = names.miao;
            reign.miaohao_suffix = names.miao_suffix;
            reign.shi_reason = names.reason;
            reign.shi_draft = names.draft;
            reign.shi_lean = names.lean;
            reign.shihao_long = names.HasTemple && (empire.data.long_posthumous || empire.data.show_long_posthumous)
                ? LongName(names.shi, reign.is_first) : null;
        }

        // 封国国君的单字谥(见 FeudalPosthumousSystem)：没有帝王那样的在位统计，只看享国年数、享年、
        // 是否死于非命和封国大小。usedText 为本封国已用过的谥字
        public static (string shi, string reason) DecideVassal(int years, int age, bool killed, int cities,
            HashSet<string> usedText)
        {
            string Choose(string[] chars) => Pick("rule_shihao_", ShiKeys, chars, usedText);
            if (age >= 0 && age < 20) return (Choose(new[] { "殇", "冲", "悼" }), "posthumous_reason_young");
            if (killed) return (Choose(new[] { "烈", "愍", "庄" }), "posthumous_reason_vassal_killed");
            if (years >= 0 && years < 2) return (Choose(new[] { "悼", "怀" }), "posthumous_reason_short");
            if (cities >= 6) return (Choose(new[] { "桓", "武", "威" }), "posthumous_reason_vassal_great");
            if (years >= 30) return (Choose(new[] { "文", "景", "康", "穆", "成" }), "posthumous_reason_prosperous");
            return (Choose(new[] { "孝", "恭", "惠", "顺", "安", "简", "懿" }), "posthumous_reason_steady");
        }

        // 二世：前一位是同一朝代的开国之君
        private static bool IsSecondOfDynasty(Empire empire, EmpireCraftHistory reign)
        {
            List<EmpireCraftHistory> history = empire?.data?.history;
            int index = history?.IndexOf(reign) ?? -1;
            if (index <= 0) return false;
            EmpireCraftHistory previous = history[index - 1];
            return previous != null && !previous.is_republic && !previous.ended_dynasty &&
                   previous.dynasty_name == reign.dynasty_name && empire.IsFoundingEmperorHistory(previous);
        }

        // 候选字按顺序越靠前越贴切：从前三个未用过的里随机；全用过了就在全部候选里随机
        #region 明式长谥

        // 本朝施行"增广尊谥"(皇帝谋划 emperor_extend_posthumous)之后，有庙号的先帝得长谥：
        //   "某天某道" + 十二字美谥(开国之君十六字) + 本谥一字 + "皇帝"，如"启天弘道高明肇运圣武神功纯仁至孝文皇帝"；
        //   明制本谥之前多为"孝"字。无庙号的(失位、末代、早夭)照旧短谥(原型明建文、崇祯)。
        //   各字是本地化键 honor_shi_<字>，只在中文下显示长谥，英文仍显示短谥。
        private static readonly string[] HonorHeads =
            { "开", "启", "敬", "宪", "法", "继", "建", "承", "钦", "契", "范", "崇", "达", "应", "绍", "体" };
        private static readonly string[] HonorWays =
            { "行", "弘", "体", "崇", "立", "凝", "明", "达", "履", "隆", "合", "契", "祥", "运", "纪", "极" };
        private static readonly string[] HonorVirtues =
        {
            "英", "明", "神", "圣", "钦", "文", "昭", "武", "宽", "仁", "纯", "诚", "敬", "睿", "哲", "肃", "敦", "简", "光", "章",
            "安", "毅", "弘", "广", "洪", "恭", "俭", "庄", "渊", "懿", "显", "达", "至", "德", "功", "中", "正", "俊", "义", "大"
        };

        public static List<string> LongName(string shiKey, bool founder)
        {
            string head = HonorHeads[_rng.Next(HonorHeads.Length)];
            string way = HonorWays.Where(c => c != head).OrderBy(_ => _rng.Next()).First();
            var keys = new List<string> { Honor(head), Honor("天"), Honor(way), Honor("道") };
            string shi = LM.Get(shiKey);
            List<string> virtues = HonorVirtues.Where(c => c != head && c != way && c != shi).OrderBy(_ => _rng.Next())
                .Take(founder ? 15 : 11).ToList();
            keys.AddRange(virtues.Select(Honor));
            if (!shi.StartsWith("孝", StringComparison.Ordinal)) keys.Add(Honor("孝"));
            keys.Add(shiKey);
            return keys;
        }

        private static string Honor(string character) => "honor_shi_" + character;

        private static bool ChineseLocale()
        {
            string language = LocalizedTextManager.instance?.language;
            return language == "cz" || language == "ch";
        }

        // 谥号的显示：帝国设置开了长谥号、有长谥且在中文下为"……孝某皇帝"，否则"国号某帝"
        // 世界地图前史里没有中式谥号的君主(周天子、罗马皇帝……)：谥号记此标记，称号照剧本(office_title)显示，也不再自动定谥
        public const string ScriptedTitle = "world_map_scripted_title";

        public static string ShiTitle(EmpireCraftHistory history, Empire empire = null)
        {
            if (history == null || string.IsNullOrEmpty(history.shihao_name)) return "";
            if (history.shihao_name == ScriptedTitle) return string.IsNullOrEmpty(history.office_title) ? history.emperor ?? "" : history.office_title;
            if (history.shihao_long is { Count: > 0 } && ChineseLocale() && (empire ?? EmpireOf(history))?.data?.show_long_posthumous == true)
                return string.Concat(history.shihao_long.Select(LM.Get)) + LM.Get("emperor_suffix_long");
            return history.empire_name + LM.Get(history.shihao_name) + LM.Get("emperor_suffix");
        }

        // 这条纪年属于哪个帝国(史书里有它的)
        private static Empire EmpireOf(EmpireCraftHistory history)
        {
            if (ModClass.EMPIRE_MANAGER == null) return null;
            foreach (Empire empire in ModClass.EMPIRE_MANAGER)
                if (empire?.data != null && (empire.data.currentHistory == history || empire.data.history?.Contains(history) == true))
                    return empire;
            return null;
        }

        // 帝国设置打开长谥号：本朝有庙号、谥号的先帝补上长谥(之后定谥的先帝也给，见 EmpireCraftPlotsAddition)
        public static void EnsureLong(Empire empire)
        {
            if (empire?.data == null) return;
            foreach (EmpireCraftHistory history in CurrentDynasty(empire))
            {
                if (string.IsNullOrEmpty(history.shihao_name) || string.IsNullOrEmpty(history.miaohao_name) ||
                    history.shihao_long is { Count: > 0 }) continue;
                history.shihao_long = LongName(history.shihao_name, history.is_first);
            }
        }

        // 谥法由皇帝定：增广尊谥(长谥)或谥法从简(简谥)，一个帝国只定一次(EmpireData.posthumous_decided)。
        // 条件：华夏律令制的皇帝亲政、本朝已有三位以上定了谥号的先帝、正统 50 以上；
        // 荒淫、昏聩、暴虐之君好排场，只会增广尊谥；其余两样都可能
        private static bool CanDecide(Actor actor, out Empire empire)
        {
            empire = null;
            Kingdom kingdom = GeneralSystems.KingdomRulers.RealmOf(actor);
            return kingdom != null && CanDecide(kingdom, out empire);
        }

        // 按国判(皇帝按人认，多半没有实体，见 KingdomRulers)
        private static bool CanDecide(Kingdom kingdom, out Empire empire)
        {
            empire = kingdom?.GetEmpire();
            if (empire == null || empire.CoreKingdom != kingdom) return false;
            GeneralSystems.PersonView emperor = empire.EmperorPerson;
            if (!emperor.Alive || !empire.AllowsPosthumousNames() ||
                empire.data.posthumous_decided || empire.data.long_posthumous || empire.Mandate < 50 || !emperor.Adult ||
                kingdom.GetRegime()?.type != Regimes.RegimeType.LvLing) return false;
            return CurrentDynasty(empire).Count(history => !string.IsNullOrEmpty(history.shihao_name)) >= 3;
        }

        public static bool CanExtend(Actor actor) => CanDecide(actor, out _);

        public static bool CanExtend(Kingdom kingdom) => CanDecide(kingdom, out _);

        public static bool CanSimplify(Actor actor) => CanDecide(actor, out _) &&
            GeneralSystems.RulerQualitySystem.Of(actor) is not (GeneralSystems.RulerQualitySystem.Grade.Dissolute or
                GeneralSystems.RulerQualitySystem.Grade.Fatuous or GeneralSystems.RulerQualitySystem.Grade.Tyrant);

        public static bool CanSimplify(Kingdom kingdom) => CanDecide(kingdom, out Empire empire) &&
            GeneralSystems.RulerQualitySystem.Of(empire) is not (GeneralSystems.RulerQualitySystem.Grade.Dissolute or
                GeneralSystems.RulerQualitySystem.Grade.Fatuous or GeneralSystems.RulerQualitySystem.Grade.Tyrant);

        // 谥法从简：此后先帝只用简谥，帝国设置的长谥号随之关上(仍可在设置里打开)
        public static bool Simplify(Empire empire, Actor emperor)
        {
            if (empire?.data == null || empire.data.posthumous_decided) return false;
            empire.data.posthumous_decided = true;
            empire.data.long_posthumous = false;
            empire.data.show_long_posthumous = false;
            string text = string.Format(LM.Get("history_simplify_posthumous"), emperor?.getName() ?? "", empire.GetEmpireFullName());
            empire.RecordHistory(directContent: text, actorId: emperor?.id ?? -1L);
            TranslateHelper.LogEventMessage(text, empire.CoreKingdom);
            return true;
        }

        public static bool Extend(Empire empire, Actor emperor)
        {
            if (empire?.data == null || empire.data.long_posthumous || empire.data.posthumous_decided) return false;
            empire.data.posthumous_decided = true;
            empire.data.long_posthumous = true;
            empire.data.show_long_posthumous = true;
            foreach (EmpireCraftHistory history in CurrentDynasty(empire))
            {
                if (string.IsNullOrEmpty(history.shihao_name) || string.IsNullOrEmpty(history.miaohao_name) ||
                    history.shihao_long is { Count: > 0 }) continue;
                history.shihao_long = LongName(history.shihao_name, history.is_first);
            }
            string text = string.Format(LM.Get("history_extend_posthumous"), emperor?.getName() ?? "", empire.GetEmpireFullName());
            empire.RecordHistory(directContent: text, actorId: emperor?.id ?? -1L);
            TranslateHelper.LogEventMessage(text, empire.CoreKingdom);
            return true;
        }

        // 本朝(与最近一位君主同朝号、同姓)的历代君主
        public static List<EmpireCraftHistory> CurrentDynasty(Empire empire)
        {
            List<EmpireCraftHistory> histories = empire?.data?.history ?? new List<EmpireCraftHistory>();
            EmpireCraftHistory latest = histories.LastOrDefault(history => history != null && !history.is_republic);
            if (latest == null) return new List<EmpireCraftHistory>();
            return histories.Where(history => history != null && !history.is_republic &&
                                              history.dynasty_name == latest.dynasty_name &&
                                              history.royal_surname == latest.royal_surname).ToList();
        }

        #endregion

        // 先从这一类的候选里挑本朝没用过的；都用过了从同基调的递补字里挑没用过的；再没有才重复
        private static string Pick(string prefix, Dictionary<string, string> table, string[] chars,
            HashSet<string> usedText, string[] fallback = null)
        {
            List<string> Keys(IEnumerable<string> list) =>
                list.Where(table.ContainsKey).Select(c => prefix + table[c]).Distinct().ToList();
            List<string> keys = Keys(chars);
            List<string> free = keys.Where(key => !usedText.Contains(LM.Get(key))).Take(3).ToList();
            if (free.Count == 0 && fallback != null)
                free = Keys(fallback).Where(key => !usedText.Contains(LM.Get(key))).ToList();
            List<string> pool = free.Count > 0 ? free : keys;
            string chosen = pool[_rng.Next(pool.Count)];
            usedText.Add(LM.Get(chosen));
            return chosen;
        }
    }
}
