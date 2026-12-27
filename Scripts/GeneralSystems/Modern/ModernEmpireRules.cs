using System;
using System.IO;
using System.Text.RegularExpressions;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 近代三种帝国的数值与算式(根目录 ModernEmpireRules.json)。只认数，不碰世界对象；用在哪里见 ModernEmpires
public sealed class ModernEmpireRules
{
    // 公民投票：共和国的得胜将领或革命元首自立；诸邦推举：同民族最强的君主国；王朝：一家世袭诸国，战败后二元化
    public enum Kind { None, Plebiscite, Federal, Dynastic }

    // 算得上一场像样的对外战争；算得上大败(打了几年、死伤占人口几成、丢了几成城，占一样就算)
    public float foreign_war_years = 1f, foreign_war_losses = 0.005f;
    public float defeat_years = 2f, defeat_losses = 0.01f, defeat_city_share = 0.15f;
    // 对外大胜之后几年内声望还在
    public int victory_fresh_years = 8;
    // 有人想称帝的年机会；投票没过几年内不再提；赞成票：底数、不信共和的人、声望(到多少算满)
    public float caesar_yearly = 0.2f;
    public int caesar_cooldown_years = 10;
    public float vote_base = 0.25f, vote_monarchist = 0.5f, vote_renown = 0.25f, vote_renown_full = 1000f;
    // 连成几座的占领地才立一个亲族王国
    public int kin_cities = 2;
    // 诸邦推举的年机会；至少几邦；国力到盟主几成的不肯奉别人为帝
    public float federal_yearly = 0.3f;
    public int federal_states = 2;
    // 至少几座城才撑得起帝号
    public int imperial_cities = 4;
    public float federal_rival_share = 0.7f;
    // 最大的异族成员国几成的城离心就要平起平坐；王朝帝国大败几回瓦解
    public float dual_unrest = 0.2f;
    public int dissolve_defeats = 2;

    public bool MajorWar(float years, float losses) => years >= foreign_war_years || losses >= foreign_war_losses;

    public bool MajorDefeat(float years, float losses, float citiesLost) =>
        years >= defeat_years || losses >= defeat_losses || citiesLost >= defeat_city_share;

    // 公民投票的赞成率。republican：信共和的人占几成
    public float Vote(float republican, double renown) => Math.Max(0f, Math.Min(1f,
        vote_base + vote_monarchist * (1f - republican) + vote_renown * (float)Math.Min(1d, Math.Max(0d, renown) / vote_renown_full)));

    public static bool Carried(float vote) => vote > 0.5f;

    // 肯奉盟主为皇帝的邦：国力够不上与它争
    public bool Accepts(double state, double leader) => state < leader * federal_rival_share;

    // 王朝帝国战败后的出路：头一回大败、最大的异族成员国离心，就二元化；再败或皇室绝嗣，瓦解
    public enum Outcome { Endure, Dual, Dissolve }

    public Outcome AfterDefeat(int defeats, bool dual, float unrest) =>
        defeats >= dissolve_defeats ? Outcome.Dissolve : !dual && unrest >= dual_unrest ? Outcome.Dual : Outcome.Endure;

    // 剧本、手改的国名去掉国体字样，好接"帝国"(法兰西共和国 → 法兰西，Kingdom of Italy → Italy)；去完太短的不去
    private static readonly Regex Head = new(@"^(the\s+)?((federal|people's|united|socialist|democratic|hellenic)\s+)*(republic|kingdom|commonwealth|union|state)\s+of\s+(the\s+)?|^(república|reino|estado|unión)(\s+(federal|unido|popular|socialista|democrática))*\s+(de\s+la\s+|de\s+los\s+|del\s+|de\s+)?", RegexOptions.IgnoreCase);
    private static readonly Regex Tail = new(@"(\s+((federal|people's|socialist|united)\s+)*(republic|kingdom|federation|commonwealth|union)|\s*(연방|인민|사회주의)?\s*(공화국|왕국|연방|연합왕국)|(社会主义|社會主義|人民|民主|联邦|聯邦)*(共和国|共和國)(联盟|聯盟)?|联合王国|聯合王國|王国|王國|合众国|合眾國|联邦|聯邦|联盟|聯盟|自治邦|(?<=..)民[国國]|(?<=..)[国國])$", RegexOptions.IgnoreCase);

    public static string Stem(string name)
    {
        string text = name?.Trim() ?? "", stem = Tail.Replace(Head.Replace(text, "", 1), "", 1).Trim();
        return stem.Length < 2 || string.Equals(stem, "United", StringComparison.OrdinalIgnoreCase) ? text : stem;
    }

    public const string FileName = "ModernEmpireRules.json";
    private static ModernEmpireRules _config;

    public static ModernEmpireRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<ModernEmpireRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][近代帝国] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new ModernEmpireRules();
        }
    }
}
