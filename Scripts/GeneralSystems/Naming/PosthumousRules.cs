using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一位先帝的一生，定庙号谥号只看这些(由 PosthumousNameGenerator.Facts 从帝王纪整理)
public sealed class ReignFacts
{
    public int Years, Age = -1;
    // 疆域(城数)：即位、极盛、身后；-1 没有记录
    public int Start = -1, Max = -1, End = -1;
    public int StartMandate = -1, EndMandate = -1;
    public int Won, Lost, Rebellions, RebellionsLost, Faults;
    public string Grade = "";
    // 开国、光复旧国号的开国、二世、末代、末代逊位、失位、死于非命、中兴、受制于人
    public bool Founder, Revived, Second, Last, Abdicated, Deposed, Killed, Restorer, Controlled;
    // 定谥时的科技时代档次
    public int Era;

    // 旧档的开国之君从 0 座城记起：不知道起家时多大，不算拓土
    public bool KnownStart => Start > 0;
    public double Growth => KnownStart ? Math.Max(Max, End) / (double)Start : 1d;
    // 身后剩几成：从即位时算；不知道起家多大的，从极盛算
    public double Kept => End < 0 ? 1d : KnownStart ? End / (double)Start : Max > 0 ? End / (double)Max : 1d;
}

// 一条功过：键见语言文件 posthumous_merit_<键>
public readonly struct PosthumousMerit
{
    public readonly string Key;
    public readonly int Points;

    public PosthumousMerit(string key, int points)
    {
        Key = key;
        Points = points;
    }
}

// 一类谥法：什么时候立庙号(none 不立，late 后世才立、早期要大功德，always 都立)、称祖还是称宗、用字(双字见 pairs)
public sealed class PosthumousCategory
{
    public string policy = "none";
    public bool zu;
    public List<string> temple = new(), shi = new(), pairs = new();
}

public sealed class PosthumousVerdict
{
    public string Category = "steady";
    // 1 美谥，0 平谥，-1 恶谥，-2 哀谥(夭、废、亡国，不论功过)
    public int Tone;
    public int Score;
    public bool Temple, Zu, Pair;
}

// 谥法：一生功过折成分，按分数与结局归类，再按类取字。数值与字表在根目录 PosthumousRules.json；这里只算数，不碰世界对象。
//   · 庙号按时代由严到宽：早期只有开国、中兴、开疆、二世有为与大功德之君立庙，其余只称谥号；
//     到了后世(temple_era 档起)正常在位的都立，昏暴之君也立，只是用字差；
//   · 谥号单字为主，功德格外突出的用双字；单字本朝用尽了也改用双字(见 PosthumousNameGenerator)；
//   · lean 是谥议时的偏向(子为父讳、得位不正者贬前君、权臣当国，见 PosthumousCourt)，0 为朝臣按功过拟的。
public sealed class PosthumousRules
{
    public int good_score = 20, bad_score = -20, great_score = 40, pair_score = 45;
    public int temple_era = 5;
    public int young_age = 16, youth_age = 20, youth_years = 5, short_years = 2, last_long_years = 15;
    public float expand_ratio = 1.5f, great_expand_ratio = 2f, second_growth = 1.2f;

    public int founder = 30, restorer = 25;
    public float expand_per_double = 18f, loss = 50f;
    public int expand_max = 30, war = 5, war_max = 20, crushed = 2, crushed_max = 8, revolt_lost = -12, revolt_lost_max = -36;
    public int mandate_divisor = 4, mandate_max = 12;
    public int long_years = 25, long_merit = 8, reign_years = 40, reign_merit = 12;
    public int controlled = -8, fault = -4, fault_max = -20, fault_many = 4;
    public Dictionary<string, int> grades = new();

    public int lean_filial = 12, lean_hostile = -30, lean_minister_puppet = 8, lean_minister = -15, overrule_mandate = 1;
    public int collateral_mandate = 55, collateral_cost = 2, founder_honor_mandate = 1;
    public int revise_mandate = 40, restore_mandate = 2, strip_mandate = -1;
    public List<string> honored_shi = new();
    public Dictionary<string, PosthumousCategory> categories = new();

    public PosthumousCategory Category(string id) =>
        id != null && categories.TryGetValue(id, out PosthumousCategory category) && category != null ? category : new PosthumousCategory();

    // 一生功过，一条一条列(0 分的不列)
    public List<PosthumousMerit> Weigh(ReignFacts reign)
    {
        var merits = new List<PosthumousMerit>();
        void Add(string key, double points)
        {
            int rounded = (int)Math.Round(points);
            if (rounded != 0) merits.Add(new PosthumousMerit(key, rounded));
        }
        if (reign.Founder) Add("founder", founder);
        if (reign.Restorer) Add("restorer", restorer);
        if (reign.Growth > 1d) Add("expand", Math.Min(expand_max, Math.Log(reign.Growth, 2d) * expand_per_double));
        if (reign.Kept < 1d) Add("loss", -(1d - reign.Kept) * loss);
        Add("war", Math.Max(-war_max, Math.Min(war_max, (reign.Won - reign.Lost) * war)));
        Add("crushed", Math.Min(crushed_max, Math.Max(0, reign.Rebellions - reign.RebellionsLost) * crushed));
        Add("revolt_lost", Math.Max(revolt_lost_max, reign.RebellionsLost * revolt_lost));
        // 开国之初人心最盛，往后回落是常情，不记开国之君的过
        if (reign.StartMandate >= 0 && reign.EndMandate >= 0)
        {
            int change = (reign.EndMandate - reign.StartMandate) / Math.Max(1, mandate_divisor);
            if (change > 0 || !reign.Founder) Add("mandate", Math.Max(-mandate_max, Math.Min(mandate_max, change)));
        }
        if (reign.Kept >= 0.8d)
            Add("years", reign.Years >= reign_years ? reign_merit : reign.Years >= long_years ? long_merit : 0);
        if (!string.IsNullOrEmpty(reign.Grade) && grades.TryGetValue(reign.Grade, out int grade)) Add("grade_" + reign.Grade.ToLowerInvariant(), grade);
        if (reign.Controlled) Add("controlled", controlled);
        Add("fault", Math.Max(fault_max, reign.Faults * fault));
        return merits;
    }

    public PosthumousVerdict Judge(ReignFacts reign, int lean = 0)
    {
        int score = Weigh(reign).Sum(merit => merit.Points) + lean;
        int tone = score >= good_score ? 1 : score <= bad_score ? -1 : 0;
        var verdict = new PosthumousVerdict { Score = score, Tone = tone };
        verdict.Category = Sort(reign, score, verdict);
        PosthumousCategory category = Category(verdict.Category);
        verdict.Zu = category.zu;
        verdict.Temple = category.policy switch
        {
            "always" => true,
            "late" => reign.Era >= temple_era || verdict.Tone > 0 && score >= great_score,
            _ => false
        };
        verdict.Pair = verdict.Tone > 0 && score >= pair_score;
        return verdict;
    }

    private string Sort(ReignFacts reign, int score, PosthumousVerdict verdict)
    {
        int tone = verdict.Tone;
        // 末代：新朝为亡国之君定谥，不立庙号
        if (reign.Last)
        {
            verdict.Tone = -2;
            if (reign.Abdicated) return "abdicate";
            if (tone < 0 && (reign.Grade is "Tyrant" or "Dissolute" or "Fatuous"))
            {
                verdict.Tone = -1;
                return "fallen_bad";
            }
            return reign.Years >= last_long_years ? "fallen_long" : "fallen";
        }
        if (reign.Founder)
        {
            verdict.Tone = 1;
            if (reign.Revived) return "founder_revived";
            // 自己打下的又在自己手里败掉：庙号照立，谥不称武
            if (tone < 0)
            {
                verdict.Tone = 0;
                return "founder_poor";
            }
            return reign.Growth >= great_expand_ratio || reign.Won >= 2 && reign.Won > reign.Lost ? "founder_great" : "founder";
        }
        // 早夭：未成年，或弱冠之前在位没几年
        if (reign.Age >= 0 && (reign.Age < young_age || reign.Age < youth_age && reign.Years < youth_years))
        {
            verdict.Tone = -2;
            return "young";
        }
        if (reign.Deposed)
        {
            verdict.Tone = tone < 0 ? -1 : -2;
            return tone < 0 ? "deposed_bad" : tone > 0 ? "deposed_good" : "deposed";
        }
        if (reign.Years < short_years)
        {
            verdict.Tone = -2;
            return "short";
        }
        if (reign.Killed && tone <= 0)
        {
            verdict.Tone = -2;
            return "slain";
        }
        if (tone < 0)
            return reign.Grade switch
            {
                "Tyrant" => "tyrant",
                "Dissolute" => "dissolute",
                "Fatuous" => "fatuous",
                "Weak" when reign.Controlled => "puppet",
                _ => reign.Faults >= fault_many ? "diary" : reign.RebellionsLost >= 2 ? "rebellion" : "disaster"
            };
        if (tone > 0)
        {
            if (reign.Restorer) return "restorer";
            if (reign.Growth >= great_expand_ratio) return "conqueror_great";
            if (reign.Second) return "second";
            if (reign.Growth >= expand_ratio) return "conqueror";
            if (reign.Won >= 2 && reign.Won > reign.Lost * 2 && reign.Grade != "Wise") return "martial";
            return reign.Years >= long_years ? "prosperous" : "worthy";
        }
        if (reign.Controlled && reign.Grade == "Weak") return "puppet";
        return score < 0 ? "mediocre" : "steady";
    }

    // 已定的谥字是哪一类口气：旧档没记，按字认(双字看末字)
    public static int ToneOf(string shi)
    {
        if (string.IsNullOrEmpty(shi)) return 0;
        string last = shi.Substring(shi.Length - 1);
        if ("炀煬幽灵靈厉厲荒戾".Contains(last)) return -1;
        if ("哀思愍殇殤冲沖悼怀懷献獻末".Contains(last)) return -2;
        return "恭惠顺順安穆简簡懿成平宁寧僖孝和".Contains(last) ? 0 : 1;
    }

    public const string FileName = "PosthumousRules.json";
    private static PosthumousRules _config;

    public static PosthumousRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<PosthumousRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][谥法] {FileName} 读取失败：{exception.Message}");
            }
            return _config ??= new PosthumousRules();
        }
    }
}
