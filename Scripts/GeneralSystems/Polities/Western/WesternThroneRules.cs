using System;
using System.IO;
using EmpireCraft.Scripts.Enums;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方六种文化怎么传位(根目录 WesternThroneRules.json)。算法只认数，不碰世界对象；用在哪里见 WesternThrones
public sealed class WesternThroneRules
{
    // 分国：诸子各得一份；轮位：兄弟在先，再轮到长兄之子；共治：生前立的共治皇帝；收养：皇帝指定、没有成年儿子就收养能人；
    // 推举：王族成年男子里看名望与兵力；长子：嫡长子
    public enum Custom { None, Divide, Rota, Colleague, Adoption, Acclaim, Eldest }

    // 帝号分东西两边，各有名额(古典罗马不行封建制，本就不走帝号定级)
    public enum Side { West, East }

    // 轮位：一家占几国以上才算有大位；先君的成年儿子不服的机会
    public int senior_realms = 2;
    public float son_defies = 0.3f;
    // 共治：多大年纪或在位几年可以立；没立就去世，兵最多的将军夺位的机会
    public int colleague_age = 40, colleague_reign = 5;
    public float usurp = 0.4f;
    // 收养：多大年纪还没有成年儿子就收养；没有指定继承人时至多几位主将各据一方、各要几城
    public int adopt_age = 40, claimants = 3, claimant_cities = 2;
    // 够条件以后每年有多大机会真去立共治、收养：拖着没立就去世的，将军、军团才有空子
    public float name_yearly = 0.06f;
    // 推举：名望、兵力各算几分
    public float renown_weight = 1f, troops_weight = 1f;
    // 称帝：寻常兼有几国、雄主自行加冕要几国、维京要几国、斯拉夫占同文化几成的城、王朝称帝君临几国且传过几代、东西每边几个皇帝
    public int kingdoms_needed = 2, conqueror_kingdoms = 3, viking_kingdoms = 3;
    public float slavic_share = 0.5f;
    public int dynasty_kingdoms = 3, dynasty_reigns = 2, side_cap = 1;

    // 哪种文化用哪种传位：contract 已行封建契约，centralized 已行中央集权，feudal 已封建化
    public static Custom Of(string culture, bool contract, bool centralized, bool feudal) => culture switch
    {
        "Germanic" or "Frankish" => contract || centralized ? Custom.Eldest : Custom.Divide,
        "Slavonic" => centralized ? Custom.Eldest : Custom.Rota,
        "Hellenic" => Custom.Colleague,
        "Roma" => feudal ? Custom.Eldest : Custom.Adoption,
        "Viking" => contract || centralized ? Custom.Eldest : Custom.Acclaim,
        _ => Custom.None
    };

    // 落到继承法上是哪一种
    public static SuccessionLawType LawOf(Custom custom) => custom switch
    {
        Custom.Divide => SuccessionLawType.分割继承法,
        Custom.Rota => SuccessionLawType.兄终弟及,
        _ => SuccessionLawType.嫡长子继承法
    };

    // 身后不分国的
    public static bool Whole(Custom custom) => custom is Custom.Colleague or Custom.Adoption or Custom.Rota;

    // 大国身后诸子裂土、各自独立的：行长子继承的不裂，次子只在国内受封
    public static bool Splits(Custom custom) => !Whole(custom) && custom != Custom.Eldest;

    public static Side SideOf(string culture) => culture switch
    {
        "Slavonic" or "Hellenic" => Side.East,
        _ => Side.West
    };

    // 称帝时的处境：held 兼有几国(联姻兼领的也算)；crowned 受过加冕、无须加冕或由诸侯选出；universal 握普世之名；
    // conqueror 雄主在位；centralized 已行中央集权；share 占同文化几成的城；romanHeir 接得过罗马名号；
    // seat 占着帝都；seatKnown 世上有过帝都；dynastic 王朝称帝且各国还合在一起；granted 神力加冕、剧本注定或近代帝国；modern 已是近代国家
    public struct Standing
    {
        public string culture;
        public int held, current;
        public bool crowned, universal, conqueror, centralized, romanHeir, seat, seatKnown, dynastic, granted, selfCrowned, modern;
        public float share;
    }

    public int KingdomsFor(string culture) => culture == "Viking" ? viking_kingdoms : kingdoms_needed;

    // 雄主凭三国自行加冕的(身后不够三国就降回)
    public bool SelfCrowns(Standing now) => now.culture == "Frankish" && now.conqueror && now.held >= conqueror_kingdoms;

    private bool Entitled(Standing now)
    {
        if (now.granted || now.dynastic) return true;
        // 近代国家不再走中世纪的路：已经称帝的帝号保留，没称的看 ModernEmpires
        if (now.modern) return now.current >= WesternRankRule.Emperor || now.universal;
        bool reigning = now.current >= WesternRankRule.Emperor && !now.selfCrowned;
        return now.culture switch
        {
            // 希腊只认帝都；世上还没有过帝都的，兼有两国的头一位
            "Hellenic" => now.seatKnown ? now.seat : now.universal || now.held >= kingdoms_needed,
            "Slavonic" => now.universal || now.romanHeir || now.centralized && now.share > slavic_share,
            "Viking" => now.universal || now.held >= viking_kingdoms,
            _ => now.universal || SelfCrowns(now) || now.held >= kingdoms_needed && (now.crowned || reigning)
        };
    }

    // 王国、诸王之王还是帝国。others 同一边别家的帝号数，满了就暂称诸王之王(已经称帝、神力加冕、王朝称帝的不受限)
    public int Rank(Standing now, int others, out bool capped)
    {
        bool entitled = Entitled(now);
        capped = entitled && !now.granted && !now.dynastic && now.current < WesternRankRule.Emperor && others >= side_cap;
        if (entitled && !capped) return WesternRankRule.Emperor;
        return capped || now.held >= kingdoms_needed ? WesternRankRule.HighKing : WesternRankRule.King;
    }

    // 不够格了当年就丢帝号的：希腊失了帝都、维京共主散了、自行加冕的雄主身故。别的有宽限
    public static bool LosesAtOnce(string culture, bool selfCrowned) => culture is "Hellenic" or "Viking" || selfCrowned;

    // 王朝称帝：一家君临够几国、传过够几代，且自家帝号快保不住或别家新近称帝
    public bool DynastyProclaims(int realms, int reigns, bool titleAtRisk, bool rivalProclaimed) =>
        realms >= dynasty_kingdoms && reigns >= dynasty_reigns && (titleAtRisk || rivalProclaimed);

    public bool MayNameColleague(int age, int reign) => age >= colleague_age || reign >= colleague_reign;

    public double Acclaim(double renown, double troopShare) => renown * renown_weight * (1d + troopShare * troops_weight);

    public const string FileName = "WesternThroneRules.json";
    private static WesternThroneRules _config;

    public static WesternThroneRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<WesternThroneRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][西方] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new WesternThroneRules();
        }
    }
}
