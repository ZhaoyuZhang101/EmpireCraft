using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems.EmpireLaw;

public enum LawCategory
{
    王权与国家安全,
    官制与行政,
    刑法,
    财产与经济,
    土地与农业,
    军事,
    婚姻与家族,
    宗教与礼制,
    商贸与契约,
    城市与公共秩序
}

public enum LawType
{
    谋反 = 0,
    叛国 = 1,
    篡位 = 2,
    私通敌国 = 3,
    伪造诏令 = 4,
    煽动叛乱 = 5,

    贪污 = 6,
    受贿 = 7,
    买官 = 8,
    卖官 = 9,
    滥用职权 = 10,
    玩忽职守 = 11,
    冒充官员 = 12,

    杀人 = 13,
    故意伤害 = 14,
    强奸 = 15,
    绑架 = 16,
    放火 = 17,
    投毒 = 18,
    陷害 = 19,
    抢劫 = 20,
    盗窃 = 21,

    诈骗 = 22,
    伪造货币 = 23,
    偷税漏税 = 24,
    走私 = 25,
    哄抬物价 = 26,
    非法侵占土地 = 27,

    破坏农田 = 28,
    破坏水利 = 29,
    隐瞒田亩 = 30,
    逃避徭役 = 31,

    临阵脱逃 = 32,
    违抗军令 = 33,
    私卖军械 = 34,
    谎报军功 = 35,
    抢掠平民 = 36,

    重婚 = 37,
    遗弃家庭 = 38,
    虐待亲属 = 39,
    非法继承 = 40,
    伪造血统 = 41,

    亵渎神庙 = 42,
    破坏祭祀 = 43,
    冒充神职 = 44,
    宣扬异端 = 45,

    违约 = 46,
    伪造契约 = 47,
    欺诈交易 = 48,
    缺斤少两 = 49,

    非法持械 = 50,
    聚众斗殴 = 51,
    违反宵禁 = 52,
    扰乱集市 = 53,
    污染水源 = 54,
    散布恐慌谣言 = 55,
    过于强大 = 56,
    逃人法 = 57
}

public enum PunishmentLevel
{
    无罪,
    罚金,
    笞刑,
    杖刑,
    监禁,
    流放,
    没收财产,
    剥夺爵位,
    剥夺官职,
    死刑,
    夷三族
}

public class EmpireLawConfig
{
    public List<Law> Laws { get; set; } = new List<Law>();
}

public class Law
{
    public LawType Type { get; set; }
    public LawCategory Category { get; set; }
    public string Name { get; set; }
    public string Description { get; set; }
    public bool IsForbidden { get; set; } = false;
    public bool AffectDescendants { get; set; } = false;
    public List<PunishmentLevel> Punishments { get; set; }
    public string Note { get; set; }
}

public class LawEnforcementContext
{
    public Actor Actor { get; set; }
    public Kingdom Kingdom { get; set; }
    public Regimes.Regime Regime { get; set; }
    public LawType LawType { get; set; }
    public Law Law { get; set; }
    public string CrimeDate { get; set; }
    public List<PunishmentLevel> AppliedPunishments { get; set; } = new();

    // —— 量刑、卷宗与日志(2026-11 起)。立案时(PrepareEnforcement)记下犯人的名号与身份：施刑后罢了官、
    // 伏了诛，日志里仍写原来的官衔，前科仍记在原来的族谱身份上 ——
    public PersonalClanIdentity Identity { get; set; }
    public string ActorName { get; set; }
    public string ActorLogName { get; set; }
    public UnityEngine.Color? ActorColorText { get; set; }
    // 上公屏(官员、君主、有爵位封号的人；当场拿获的要人)
    public bool Broadcast { get; set; }
    // 当场拿获、罪证确凿(Prosecute)
    public bool Explicit { get; set; }
    // 案由(本地化键)与告发者
    public string ReasonKey { get; set; }
    public Actor Accuser { get; set; }
    // 告发者没有实体时按人记(纯净地图下的数据官员查账告发，见 TerminalHost.Audit)；有实体的照旧记在 Accuser
    public PersonView AccuserPerson { get; set; }
    // 十恶：不减等、不许赎、不在大赦之列
    public bool Grave { get; set; }
    // 本国宽严(-1 宽仁 ~ +1 严苛)
    public float Severity { get; set; }
    // 律文本来的刑罚、量刑后要施的刑罚
    public List<PunishmentLevel> BasePunishments { get; set; } = new();
    public List<PunishmentLevel> Sentence { get; set; } = new();
    public bool Reduced { get; set; }
    public bool Escalated { get; set; }
    // 从重而刑等已到顶(加不至死)：监禁的刑期加五成
    public bool PrisonBoost { get; set; }
    // 赎金、罚金(实收)
    public int RansomPaid { get; set; }
    public int FinePaid { get; set; }
    // 监禁的刑期(年)；LifeTerm：现代废死改判的长期监禁
    public int PrisonYears { get; set; }
    public bool LifeTerm { get; set; }
    // 量刑说明(本地化键，可带一个参数："键|参数")
    public List<string> Notes { get; set; } = new();
    public LawCaseOutcome Outcome { get; set; }
    public bool CaseRecorded { get; set; }
    // 量刑天平(见 SentencingScale)：加减了几等(正加负减)；犯人是皇室；减到免削爵；皇室罢官不禁锢子孙
    public int ScaleShift { get; set; }
    public bool RoyalKin { get; set; }
    public bool SparePeerage { get; set; }
    public bool NoDescendantBan { get; set; }
    // 赃额(这桩未发之罪累计贪墨的数目，见 CrimeRecord.amount)与这一案的天平读数
    public int Loot { get; set; }
    public SentencingScaleInfo Scale { get; set; }
    // 宗人府议处：削爵改降一等；废储；废为庶人(见 EmpireLawSystem.ApplyRoyalCourt)
    public bool DemotePeerage { get; set; }
    public bool DeposeHeir { get; set; }
    // 犯人所在的派系(硬判的怨望记在这一派，见 ApplyScaleCosts；施刑前记下，伏诛后也找得到)
    public Regimes.FixedFaction Faction { get; set; }
    public bool StripRoyal { get; set; }
    // 犯人是虚拟族人(族谱在世、地图上没有实体；2026-12-01 用户定"神力判罪也能判虚拟族人")：Actor 为空，
    // 人按 Identity 读写(见 PersonView、EmpireLawSystem.ApplyVirtualPunishment)。地图上的人恒为 false，走原来的路子
    public bool Virtual { get; set; }
    // 立案时已判过管辖(PrepareEnforcement)：没有实体的人管辖按官职所属认，罢了官就认不出原来的朝廷，施刑时不再重判
    public bool JurisdictionHeld { get; set; }
    public PersonView Person => Actor != null ? PersonView.Of(Actor) : PersonView.Of(Identity);

    public string LawName => EmpireLawSystem.GetLawName(LawType);
}

public static partial class EmpireLawSystem
{
    private const string AUTO_SCAN_KEY = "empire_law_auto_scan";
    private const string MERCENARY_OVERMIGHTY_KEY = "law_mercenary_overmighty";

    // 自动犯罪(官员、城主、有爵者每年一查)的概率倍数。原设计每人每年约四成犯一条、两三成被查出，
    // 几年内朝堂几乎人人罢官抄家；压到五分之一，一个官员一生大约被查办一两次(用户 2026-11-05 选"修 bug 并调低频率")
    private const float AutoCrimeScale = 0.2f;
    // 不在帝国里、不到这么多城的小国：寻常案子、大赦不上公屏(卷宗照记)
    private const int SmallRealmCities = 3;

    public static Dictionary<LawType, Law> Laws { get; set; } = new Dictionary<LawType, Law>();
    // 时代、政体、宽严、十恶、赎金、刑期(EmpireLawEras.json；读不到用默认值)
    public static EmpireLawEraConfig Eras { get; set; } = EmpireLawEraConfig.Defaults();

    // 世界法则「执行律法」(默认开)：关了不再自动定罪量刑，揭发罪行也定不了罪
    public static bool Enabled => EmpireCraftWorldLawLibrary.empirecraft_law_enforce_laws?.isEnabled() == true;

    // 2026-04 起这里没人调用(律法表一直是空的，所有定罪都直接跳过)；11-05 恢复，读不进来也不拖垮模组初始化
    public static void init()
    {
        string path = Path.Combine(ModClass._declare.FolderPath, "Scripts", "GeneralSystems", "EmpireLaw", "EmpireLawConfig.json");
        try
        {
            if (!File.Exists(path))
            {
                Laws = new Dictionary<LawType, Law>();
                LogService.LogWarning($"[律法] 没有找到 {path}，不执行律法");
                return;
            }
            LoadFromJson(path);
            LogService.LogInfo($"[律法] 读入 {Laws.Count} 条律法");
            Eras = EmpireLawEraConfig.Load(Path.Combine(Path.GetDirectoryName(path) ?? "", EmpireLawEraConfig.FileName));
        }
        catch (Exception exception)
        {
            Laws = new Dictionary<LawType, Law>();
            LogService.LogError($"[律法] 读取 EmpireLawConfig.json 失败，不执行律法：{exception}");
        }
    }

    // 逐条读：一条写错(罪名不在 LawType 里之类)只跳过这一条并记日志，不连累整份
    public static void LoadFromJson(string path)
    {
        string json = File.ReadAllText(path);
        JToken token = JToken.Parse(json);
        JArray items = token.Type == JTokenType.Array ? (JArray)token : token["Laws"] as JArray;

        Laws = new Dictionary<LawType, Law>();
        if (items == null) return;

        for (int i = 0; i < items.Count; i++)
        {
            Law law;
            try
            {
                law = items[i].ToObject<Law>();
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[律法] 第 {i + 1} 条读不进来，跳过：{exception.Message}");
                continue;
            }
            if (law != null && !Laws.ContainsKey(law.Type))
            {
                Laws.Add(law.Type, law);
            }
        }
    }

    // 没配这条罪就是没有这条律法(以前取表里第一条，缺条时会错拿谋反的死刑、夷三族)
    public static Law GetConfig(this LawType type)
    {
        return Laws.TryGetValue(type, out Law law) ? law : null;
    }

    public static bool HasLaw(this Regimes.Regime regime, LawType type)
    {
        return regime != null && regime.laws != null && regime.laws.Contains(type);
    }

    public static bool HasLaw(this Kingdom kingdom, LawType type)
    {
        return kingdom != null && kingdom.GetRegime().HasLaw(type);
    }

    // 管辖权(名字沿用旧名，独立王国也走这里)：
    //   · 帝国之内按帝国：成员国的人归本帝国论处；成员资格不等于管辖权——地方不得控告、处置天子，
    //     中央(核心国)照旧可以(含现代宪政的审判)；
    //   · 不在帝国里的国家(2026-11 起)：本国只管本国的人；本国君主不受本国审判，现代政体走宪政程序可以审。
    public static bool CanEnforceLawInEmpireScope(Actor actor, Kingdom kingdom)
    {
        // 世界法则「律法」关着：谁也不管，记罪、审判都不走(2026-12-08 用户：世界法则不生效)
        if (!Enabled) return false;
        if (actor == null || actor.isRekt() || kingdom == null || kingdom.isRekt())
        {
            return false;
        }
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return false;

        if (!kingdom.IsInEmpire())
        {
            if (actor.kingdom != kingdom) return false;
            // 本国之主按人认(君主改纯数据的国里落成的君主实体不是原版 king，见 KingdomRulerChecks)
            return actor != kingdom.king && !(KingdomRulers.DataMode(kingdom) && actor.IsRulerPerson()) || ModernStability.IsModern(kingdom);
        }

        Empire empire = kingdom.GetEmpire();
        if (empire == null || empire.isRekt() || empire.IsArchived())
        {
            return false;
        }

        // Membership is not jurisdiction: local authorities cannot accuse or punish the sovereign.
        // Central procedures keep their existing rules, including modern constitutional cases.
        if ((actor == empire.Emperor || KingdomRulers.Active && actor.kingdom == empire.CoreKingdom && actor.IsEmperorPerson()) &&
            kingdom != empire.CoreKingdom) return false;

        if (!actor.hasKingdom() || !actor.kingdom.IsInEmpire())
        {
            return false;
        }

        return actor.kingdom.GetEmpireID() == kingdom.GetEmpireID();
    }

    public static bool CanEnforceLaw(Actor actor, Kingdom kingdom) => CanEnforceLawInEmpireScope(actor, kingdom);

    // 管不管得着(按人物：有实体的照实体判；虚拟族人不是君主，按所在城现在的国判)
    public static bool CanEnforceLawInEmpireScope(PersonView person, Kingdom kingdom)
    {
        if (!Enabled) return false;
        if (person.Body != null) return CanEnforceLawInEmpireScope(person.Body, kingdom);
        if (!person.Alive || kingdom == null || kingdom.isRekt()) return false;
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return false;
        // 归哪国管：在任的按官职所属(中枢官看朝廷)，不在任的看所在城(见 FactionPeople.KingdomOf)
        Kingdom own = FactionPeople.KingdomOf(person);
        if (!kingdom.IsInEmpire()) return own == kingdom;
        Empire empire = kingdom.GetEmpire();
        if (empire == null || empire.isRekt() || empire.IsArchived()) return false;
        if (own == null || !own.IsInEmpire()) return false;
        return own.GetEmpireID() == kingdom.GetEmpireID();
    }

    // 这桩未发的罪归不归 kingdom 管：帝国之内按帝国(独立时犯下的按国)，不在帝国里的按本国
    private static bool InJurisdiction(CrimeRecord record, Kingdom kingdom)
    {
        if (record == null || kingdom == null) return false;
        if (kingdom.IsInEmpire())
        {
            long empireId = kingdom.GetEmpireID();
            return record.empire_id >= 0 ? record.empire_id == empireId : record.kingdom_id == kingdom.getID();
        }
        return record.kingdom_id == kingdom.getID();
    }

    public static LawEnforcementContext TryEnforceLaw(this Actor actor, LawType type, Kingdom kingdom)
    {
        return TryEnforceLaw(actor, type, kingdom, null, null);
    }

    public static LawEnforcementContext TryEnforceLaw(Actor actor, LawType type, Kingdom kingdom,
        Action<LawEnforcementContext> extraPunishment)
    {
        return TryEnforceLaw(actor, type, kingdom, extraPunishment, null);
    }

    // 能按这条律法论处时给出案情，不施刑(揭发罪行的计谋自己定罪还是开释，见 EmpireCraftPlotsAddition)。
    // 立案时记下犯人的名号、身份与上不上公屏(施刑后罢了官、伏了诛也照原样记)
    public static LawEnforcementContext PrepareEnforcement(Actor actor, LawType type, Kingdom kingdom, string crimeDate = null)
    {
        if (!Enabled) return null;
        if (actor == null || actor.isRekt() || !actor.isAlive()) return null;
        if (kingdom == null)
        {
            kingdom = actor.kingdom;
        }
        if (kingdom == null || kingdom.isRekt()) return null;
        if (!CanEnforceLawInEmpireScope(actor, kingdom)) return null;

        Regimes.Regime regime = kingdom.GetRegime();
        if (!regime.HasLaw(type))
        {
            return null;
        }

        Law law = type.GetConfig();
        if (law == null)
        {
            return null;
        }

        var context = new LawEnforcementContext
        {
            Actor = actor,
            Kingdom = kingdom,
            Regime = regime,
            LawType = type,
            Law = law,
            CrimeDate = crimeDate,
            Grave = IsGraveCrime(type),
            Identity = actor.GetPersonalIdentity(),
            ActorName = actor.getName()
        };
        try
        {
            context.ActorLogName = TranslateHelper.GetActorFullLogName(actor);
            context.ActorColorText = actor.getColor()?._color_text;
        }
        catch (Exception)
        {
            context.ActorLogName = actor.getName();
        }
        // 年审查出的寻常案子：独立的小国(不到 SmallRealmCities 城)不上公屏，免得刷屏
        context.Broadcast = TranslateHelper.ShouldBroadcastLawActor(actor) &&
                            (kingdom.IsInEmpire() || kingdom.countCities() >= SmallRealmCities);
        return context;
    }

    // 当场拿获、罪证确凿：不掷发现骰，直接按律论处(走完整的量刑：时代与政体、宽严、八议减等、赎刑)，记卷宗与日志。
    // reasonKey 为可选的本地化键，写进卷宗备注和日志(如 "law_reason_failed_rebellion")；accuser 可空。
    // 律法关闭、本政体无此律、无管辖权、本人已死等返回 null。同一罪名尚未发觉的旧案一并了结
    public static LawEnforcementContext Prosecute(Actor actor, LawType type, Kingdom kingdom, string reasonKey = null, Actor accuser = null,
        PersonView accuserPerson = default)
    {
        LawEnforcementContext context = PrepareEnforcement(actor, type, kingdom);
        if (context == null) return null;
        context.Explicit = true;
        context.ReasonKey = reasonKey;
        context.Accuser = accuser != null && !accuser.isRekt() && accuser != actor ? accuser : null;
        if (context.Accuser == null) context.AccuserPerson = OtherAccuser(accuserPerson, PersonView.Of(actor));
        // 当场拿获的是实事，不论国大国小都上公屏；有名望、爵位的要人也上，不只官员
        context.Broadcast = TranslateHelper.ShouldBroadcastLawActor(actor) || actor.renown >= 30 ||
                            actor.GetPeeragesLevel() != PeeragesLevel.peerages_6 || actor.HasTitle();
        ResolvePendingRecords(context.Identity, type, context.Kingdom);
        return Execute(context, null);
    }

    // 当场拿获(按人)：地图上的照 Prosecute(Actor)(原版那一路，终端拦案照旧)；没有实体的虚拟族人(纯净地图下的数据官员)
    // 按族谱立案，同一套——案由、告发者在量刑前记上(进生平、天平、卷宗)，同名罪的未发旧案一并了结，走 ExecuteVirtual
    public static LawEnforcementContext Prosecute(PersonView person, LawType type, Kingdom kingdom, string reasonKey = null,
        Actor accuser = null, PersonView accuserPerson = default)
    {
        if (person.Body != null) return Prosecute(person.Body, type, kingdom, reasonKey, accuser, accuserPerson);
        LawEnforcementContext context = PrepareEnforcement(person, type, kingdom);
        if (context == null) return null;
        context.Explicit = true;
        context.ReasonKey = reasonKey;
        context.Accuser = accuser?.data != null && !accuser.isRekt() ? accuser : null;
        if (context.Accuser == null) context.AccuserPerson = OtherAccuser(accuserPerson, person);
        // 当场拿获的要人上公屏(同实体那一路)：在任的官员、有名望、爵位封号的
        PersonalClanIdentity identity = context.Identity;
        context.Broadcast = person.IsOnOffice() || person.Renown >= 30 ||
                            VirtualPeerage(identity) != PeeragesLevel.peerages_6 || VirtualHasTitle(identity);
        ResolvePendingRecords(identity, type, context.Kingdom);
        return ExecuteVirtual(context, null);
    }

    // 没有实体的告发者(在世、不是犯人本人)；有实体的走 Accuser
    private static PersonView OtherAccuser(PersonView accuser, PersonView subject) =>
        accuser.Body == null && accuser.Alive && accuser.Id > 0 && accuser.Id != subject.Id ? accuser : default;

    // 告发者的人物编号、名字(有实体的照 Accuser，没有的照 AccuserPerson)
    public static long AccuserId(LawEnforcementContext context) =>
        context?.Accuser?.data != null ? context.Accuser.id : context != null && context.AccuserPerson.Alive ? context.AccuserPerson.Id : -1L;

    // 致死的刑罚放最后(人死了后面的刑罚施不上)；有夷三族就不另施死刑(夷三族连本人一起)
    private static List<PunishmentLevel> OrderedPunishments(List<PunishmentLevel> punishments)
    {
        var result = new List<PunishmentLevel>();
        if (punishments == null) return result;
        result.AddRange(punishments.Where(p => p != PunishmentLevel.死刑 && p != PunishmentLevel.夷三族).Distinct());
        if (punishments.Contains(PunishmentLevel.夷三族)) result.Add(PunishmentLevel.夷三族);
        else if (punishments.Contains(PunishmentLevel.死刑)) result.Add(PunishmentLevel.死刑);
        return result;
    }

    // 发觉旧案(年审、朝堂诉求)也走完整的量刑；loot 是那桩案子累计的赃额
    public static LawEnforcementContext TryEnforceLaw(Actor actor, LawType type, Kingdom kingdom,
        Action<LawEnforcementContext> extraPunishment, string crimeDate, int loot = 0)
    {
        LawEnforcementContext context = PrepareEnforcement(actor, type, kingdom, crimeDate);
        if (context == null) return null;
        context.Loot = Math.Max(0, loot);
        return Execute(context, extraPunishment);
    }

    // 虚拟族人(族谱在世、地图上没有实体)：神力判罪的新路子只给这些人，地图上的人照旧走实体
    private static bool IsVirtualSubject(PersonView person) => person.Body == null && KinRoster.Virtual(person.Identity);

    // 立案(按人物)：有实体的照实体立案；虚拟族人按族谱立案，管辖按官职所属、不在任的按所在城现在的国
    // (见 CanEnforceLawInEmpireScope(PersonView))。上不上公屏同实体(ShouldBroadcast)：纯净地图下在任的数据官员、有官身封号的上
    public static LawEnforcementContext PrepareEnforcement(PersonView person, LawType type, Kingdom kingdom, string crimeDate = null)
    {
        if (person.Body != null) return PrepareEnforcement(person.Body, type, kingdom, crimeDate);
        if (!Enabled || !IsVirtualSubject(person)) return null;
        kingdom ??= FactionPeople.KingdomOf(person);
        if (kingdom == null || kingdom.isRekt() || !CanEnforceLawInEmpireScope(person, kingdom)) return null;
        Regimes.Regime regime = kingdom.GetRegime();
        if (!regime.HasLaw(type)) return null;
        Law law = type.GetConfig();
        if (law == null) return null;
        return new LawEnforcementContext
        {
            Kingdom = kingdom,
            Regime = regime,
            LawType = type,
            Law = law,
            CrimeDate = crimeDate,
            Grave = IsGraveCrime(type),
            Identity = person.Identity,
            ActorName = person.Name,
            ActorLogName = person.Name,
            Virtual = true,
            JurisdictionHeld = true,
            // 年审查出的寻常案子：独立的小国不上公屏(同实体那一路)
            Broadcast = ShouldBroadcast(person) && (kingdom.IsInEmpire() || kingdom.countCities() >= SmallRealmCities)
        };
    }

    // 判决上不上公屏(按人，同 TranslateHelper.ShouldBroadcastLawActor)：有实体的照实体；没有实体的看在任、官身、封号
    public static bool ShouldBroadcast(PersonView person)
    {
        if (person.Body != null) return TranslateHelper.ShouldBroadcastLawActor(person.Body);
        if (!person.Alive) return false;
        return person.IsOnOffice() || person.IsOfficer() || VirtualHasTitle(person.Identity);
    }

    // 发觉旧案(按人物)：有实体的照实体论处；虚拟族人走 ExecuteVirtual(同一套量刑)
    public static LawEnforcementContext TryEnforceLaw(PersonView person, LawType type, Kingdom kingdom,
        Action<LawEnforcementContext> extraPunishment, string crimeDate, int loot = 0)
    {
        if (person.Body != null) return TryEnforceLaw(person.Body, type, kingdom, extraPunishment, crimeDate, loot);
        LawEnforcementContext context = PrepareEnforcement(person, type, kingdom, crimeDate);
        if (context == null) return null;
        context.Loot = Math.Max(0, loot);
        return ExecuteVirtual(context, extraPunishment);
    }

    // 虚拟族人的定罪量刑，顺序同 Execute：量刑 → 收赎金 → 记生平 → 施刑(见 ApplyVirtualPunishment) → 附加处分 →
    // 宗人府与天平的代价 → 追赃整吏治 → 卷宗 → 日志。追赃整吏治按施刑前任上的官职定城与中枢(纯净地图下的数据官员)，不在任的只按本国
    private static LawEnforcementContext ExecuteVirtual(LawEnforcementContext context, Action<LawEnforcementContext> extraPunishment)
    {
        Kingdom kingdom = context.Kingdom;
        PersonalClanIdentity identity = context.Identity;
        // 追赃整吏治的城与中枢(同 Execute)：纯净地图下的数据官员在任，按施刑前任上的官职定(罢了官就认不出了)
        OfficeObject servedOffice = context.Person.GetOffice();
        City corruptionCity = servedOffice?.meta_object as City;
        bool corruptionAdministration = servedOffice != null && servedOffice.meta_object == kingdom;

        BuildSentence(context);
        PayRansom(context);
        RecordSentenceHistory(context);

        int moneyBefore = VirtualCash(context.Person);
        int moneyAfter = moneyBefore;
        foreach (PunishmentLevel punishment in OrderedPunishments(context.Sentence))
        {
            // 伏诛后家产归继承人(见 VirtualGenealogySystem.Kill)：追赃按临刑前的钱包算
            if (IsLethal(punishment)) moneyAfter = VirtualCash(context.Person);
            if (ApplyPunishment(context, punishment))
            {
                context.AppliedPunishments.Add(punishment);
            }
        }
        if (identity != null && identity.is_alive) moneyAfter = VirtualCash(context.Person);

        extraPunishment?.Invoke(context);

        ApplyRoyalCourt(context);
        ApplyScaleCosts(context);

        CorruptionSystem.OnLawEnforced(kingdom, corruptionCity, corruptionAdministration, context.LawType, context.AppliedPunishments,
            moneyBefore, moneyAfter);

        FinishCase(context);

        if (context.AppliedPunishments.Count > 0 || context.RansomPaid > 0)
        {
            LogService.LogInfo("Law enforced (virtual): " + context.LawType + " -> " + context.ActorLogName + " | " +
                               string.Join(", ", context.AppliedPunishments) + " | " + context.Outcome);
        }

        TranslateHelper.LogLawEnforcement(context);
        return context;
    }

    // 虚拟族人钱包里的钱(按 int 算罚金、赎金)
    private static int VirtualCash(PersonView person) => (int)Math.Min(int.MaxValue, Math.Max(0L, person.Money));

    // 定罪量刑、施刑、记卷宗与前科、写日志。顺序：量刑(时代政体 → 宽严 → 八议 → 赎刑) → 收赎金 → 记生平 →
    // 施刑(致死的放最后) → 附加处分 → 追赃整吏治 → 处决的后果 → 卷宗 → 日志
    private static LawEnforcementContext Execute(LawEnforcementContext context, Action<LawEnforcementContext> extraPunishment)
    {
        Actor actor = context.Actor;
        Kingdom kingdom = context.Kingdom;
        LawType type = context.LawType;

        if (context.Identity == null)
        {
            actor.CheckSpecificClan(false);
            context.Identity = actor.GetPersonalIdentity();
        }

        City corruptionCity = actor.GetOffice()?.meta_object as City;
        // 城主(纯净地图下落成的纯数据城主也认，见 CityLeaders)
        if (corruptionCity == null) corruptionCity = CityLeaders.CityOf(actor);
        bool corruptionAdministration = KingdomRulers.IsRulerOf(PersonView.Of(actor), kingdom) || actor.GetOffice()?.meta_object == kingdom;

        BuildSentence(context);
        PayRansom(context);
        RecordSentenceHistory(context);

        int moneyBefore = actor.money;
        foreach (PunishmentLevel punishment in OrderedPunishments(context.Sentence))
        {
            if (ApplyPunishment(context, punishment))
            {
                context.AppliedPunishments.Add(punishment);
            }
        }

        if (extraPunishment != null)
        {
            extraPunishment(context);
        }

        // 宗人府议处(废储、废为庶人)与量刑天平的代价(硬判、放过)
        ApplyRoyalCourt(context);
        ApplyScaleCosts(context);

        CorruptionSystem.OnLawEnforced(kingdom, corruptionCity, corruptionAdministration, type,
            context.AppliedPunishments, moneyBefore, actor.money);

        FinishCase(context);

        if (context.AppliedPunishments.Count > 0 || context.RansomPaid > 0)
        {
            LogService.LogInfo("Law enforced: " + type + " -> " + context.ActorLogName + " | " +
                               string.Join(", ", context.AppliedPunishments) + " | " + context.Outcome);
        }

        TranslateHelper.LogLawEnforcement(context);
        return context;
    }

    public static bool TryApplyOptionalPunishment(LawEnforcementContext context, PunishmentLevel punishment)
    {
        if (context == null) return false;
        if (!ApplyPunishment(context, punishment)) return false;
        context.AppliedPunishments.Add(punishment);
        return true;
    }

    public static void CheckAutomaticLawTriggers(Actor actor)
    {
        if (!Enabled) return;
        if (actor == null || actor.isRekt() || !actor.isAlive() || !actor.isAdult()) return;
        if (!ShouldAutoCheckCrimeActor(actor)) return;
        if (!actor.hasKingdom()) return;

        Kingdom kingdom = actor.kingdom;
        if (!CanEnforceLawInEmpireScope(actor, kingdom)) return;
        if (!actor.IsLawCheckDue(AUTO_SCAN_KEY, 1f)) return;

        actor.RecordLawCheck(AUTO_SCAN_KEY);

        if (TryDetectRecordedCrime(actor, kingdom)) return;
        if (TryTriggerOfficialLaws(actor, kingdom)) return;
        TryTriggerGeneralLaws(actor, kingdom);
    }

    // 每年自动查罪(按人)：有实体的照实体；没有实体的(纯净地图下的纯数据城主，见 CityLeaders)同一套——每年一查(记在按人物编号放的
    // 扩展数据里)，先查未发的旧案，再按特质、才干、钱掷官员之罪与寻常之罪(记进族谱)。归哪国管按官职所属(见 FactionPeople.KingdomOf)
    public static void CheckAutomaticLawTriggers(PersonView person)
    {
        if (person.Body != null)
        {
            CheckAutomaticLawTriggers(person.Body);
            return;
        }
        if (!Enabled || !person.Virtual || person.Id <= 0 || !ShouldAutoCheckCrime(person)) return;
        Kingdom kingdom = FactionPeople.KingdomOf(person);
        if (kingdom == null || kingdom.isRekt() || !CanEnforceLawInEmpireScope(person, kingdom)) return;
        ActorExtension.ActorExtraData data = PersonExtras.GetOrCreate(person.Id);
        data.law_check_timestamps ??= new Dictionary<string, double>();
        if (data.law_check_timestamps.TryGetValue(AUTO_SCAN_KEY, out double last) && last >= 0d &&
            Date.getYearsSince(last) < 1f) return;
        data.law_check_timestamps[AUTO_SCAN_KEY] = World.world.getCurWorldTime();

        if (TryDetectRecordedCrime(person, kingdom)) return;
        if (TryTriggerOfficialLaws(person, kingdom)) return;
        TryTriggerGeneralLaws(person, kingdom);
    }

    public static bool CheckAutomaticLawTriggersForCity(City city)
    {
        if (!Enabled) return false;
        if (city == null || city.isRekt() || !city.hasKingdom()) return false;

        Kingdom kingdom = city.kingdom;
        // 2026-11 起不在帝国里的国家也按本国律法查本国的人(以前只查帝国)
        if (kingdom == null || kingdom.isRekt() ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return false;
        if (city.isCapitalCity()) TickRealm(kingdom);

        HashSet<long> checkedActors = new HashSet<long>();

        bool TryCheckActor(Actor actor)
        {
            if (!ShouldAutoCheckCrimeActor(actor)) return false;
            if (!checkedActors.Add(actor.getID())) return false;
            CheckAutomaticLawTriggers(actor);
            return true;
        }

        // 纯净地图下城主是城官职上的纯数据人(原版 City.leader 空着，见 CityLeaders)：没有实体的按人查，同实体那一套
        bool TryCheckPerson(PersonView person)
        {
            if (person.Body != null) return TryCheckActor(person.Body);
            if (!person.Virtual || !ShouldAutoCheckCrime(person) || !checkedActors.Add(person.Id)) return false;
            CheckAutomaticLawTriggers(person);
            return true;
        }

        if (TryCheckActor(city.leader)) return true;
        if (city.leader == null && TryCheckPerson(city.LeaderPerson())) return true;
        if (TryCheckActor(city.GetOffice()?.GetActor())) return true;
        // 国君按人查(没有实体的国君同纯数据城主，按人那一套)
        if (city.isCapitalCity() && TryCheckPerson(kingdom.RulerPerson())) return true;

        foreach (Actor actor in city.units)
        {
            if (TryCheckActor(actor))
            {
                return true;
            }
        }

        return false;
    }

    // 每国每年由国家 AI 调一次(EmpireCraftKingdomBehCheckEmpireLaw)：先办狱政(刑满释放、宽仁之国恩赦)，再查拥兵自重
    public static void CheckMercenaryOvermightyLaw(Kingdom kingdom)
    {
        if (!Enabled) return;
        TickRealm(kingdom);
        if (kingdom == null || kingdom.isRekt() || !kingdom.IsInEmpire()) return;

        Empire empire = kingdom.GetEmpire();
        if (empire == null || empire.isRekt() || empire.IsArchived()) return;
        if (kingdom == empire.CoreKingdom) return;
        // 成员国君、皇帝都按人认(君主改纯数据后多半没有实体)："查过没有"有实体的记在实体的扩展数据上，
        // 没有的记在按人物编号放的扩展数据上(PersonExtras，落成、并回时跟着走)
        PersonView leader = kingdom.RulerPerson();
        PersonView emperor = empire.EmperorPerson;
        if (!leader.Alive || !emperor.Exists) return;
        if (leader.Body != null)
        {
            if (!leader.Body.IsLawCheckDue(MERCENARY_OVERMIGHTY_KEY, 1f)) return;
            leader.Body.RecordLawCheck(MERCENARY_OVERMIGHTY_KEY);
        }
        else
        {
            if (leader.Id <= 0) return;
            Dictionary<string, double> checks = PersonExtras.GetOrCreate(leader.Id).law_check_timestamps ??= new Dictionary<string, double>();
            if (checks.TryGetValue(MERCENARY_OVERMIGHTY_KEY, out double last) && last >= 0d && Date.getYearsSince(last) < 1f) return;
            checks[MERCENARY_OVERMIGHTY_KEY] = World.world.getCurWorldTime();
        }

        LawType lawType = LawType.过于强大;
        if (!kingdom.HasLaw(lawType)) return;

        int empireWarriors = empire.countWarriors();
        if (empireWarriors <= 0) return;
        if (kingdom.countTotalWarriors() * 2 < empireWarriors) return;

        int emperorInfluence = emperor.Renown;
        int leaderInfluence = leader.Renown;
        if (leaderInfluence <= 0 || emperorInfluence <= leaderInfluence) return;

        RecordCrime(leader, lawType);
    }

    private static bool TryTriggerOfficialLaws(Actor actor, Kingdom kingdom)
    {
        if (actor == null || kingdom == null) return false;

        bool isOfficial = actor.isOfficer() || actor.IsOnOffice() || actor.GetOffice() != null || actor.IsRulerPerson();
        if (!isOfficial) return false;
        return TryOfficialCrimes(PersonView.Of(actor));
    }

    // 同上，没有实体的(纯净地图下的纯数据城主)：做官的、在任的才查
    private static bool TryTriggerOfficialLaws(PersonView person, Kingdom kingdom)
    {
        if (person.Body != null) return TryTriggerOfficialLaws(person.Body, kingdom);
        if (!person.Alive || kingdom == null || !(person.IsOfficer() || person.InOffice)) return false;
        return TryOfficialCrimes(person);
    }

    // 官员之罪：地图上的人与纯数据人同一张表，倾向按特质、才干、钱(见下面各 Get*Modifier)
    private static bool TryOfficialCrimes(PersonView person)
    {
        float corruptionModifier = GetEconomicCrimeModifier(person);
        float abuseModifier = GetAuthorityCrimeModifier(person);
        float negligenceModifier = GetNeglectCrimeModifier(person);

        if (TryAutoCrime(person, LawType.受贿, 0.03f + corruptionModifier, ApplyOptionalPeerageRemoval)) return true;
        if (TryAutoCrime(person, LawType.买官, 0.02f + corruptionModifier, ApplyOptionalPeerageRemoval)) return true;
        if (TryAutoCrime(person, LawType.卖官, 0.025f + corruptionModifier, ApplyOptionalPeerageRemoval)) return true;
        if (TryAutoCrime(person, LawType.滥用职权, 0.03f + abuseModifier, ApplyOptionalPeerageRemoval)) return true;
        if (TryAutoCrime(person, LawType.玩忽职守, 0.025f + negligenceModifier, null)) return true;

        return TryAutoCrime(person, LawType.谎报军功, 0.02f + GetMilitaryCrimeModifier(person), null);
    }

    private static bool TryTriggerGeneralLaws(Actor actor, Kingdom kingdom)
    {
        if (actor == null || kingdom == null) return false;
        return TryGeneralCrimes(PersonView.Of(actor));
    }

    // 同上，没有实体的(纯净地图下的纯数据城主)
    private static bool TryTriggerGeneralLaws(PersonView person, Kingdom kingdom)
    {
        if (person.Body != null) return TryTriggerGeneralLaws(person.Body, kingdom);
        if (!person.Alive || kingdom == null) return false;
        return TryGeneralCrimes(person);
    }

    // 寻常之罪：同官员之罪，地图上的人与纯数据人同一张表
    private static bool TryGeneralCrimes(PersonView person)
    {
        float economicModifier = GetEconomicCrimeModifier(person);
        float violentModifier = GetViolentCrimeModifier(person);
        float deceitModifier = GetDeceitCrimeModifier(person);
        float disorderModifier = GetDisorderCrimeModifier(person);

        if (TryAutoCrime(person, LawType.杀人, 0.005f + violentModifier, null)) return true;
        if (TryAutoCrime(person, LawType.故意伤害, 0.015f + violentModifier, null)) return true;
        if (TryAutoCrime(person, LawType.绑架, 0.008f + violentModifier + deceitModifier * 0.5f, null)) return true;
        if (TryAutoCrime(person, LawType.陷害, 0.012f + deceitModifier, null)) return true;
        if (TryAutoCrime(person, LawType.盗窃, 0.02f + economicModifier, null)) return true;
        if (TryAutoCrime(person, LawType.诈骗, 0.02f + deceitModifier + economicModifier * 0.5f, null)) return true;
        if (TryAutoCrime(person, LawType.偷税漏税, 0.02f + economicModifier, null)) return true;
        if (TryAutoCrime(person, LawType.走私, 0.015f + economicModifier + deceitModifier * 0.5f, null)) return true;
        if (TryAutoCrime(person, LawType.哄抬物价, 0.012f + economicModifier, null)) return true;
        if (TryAutoCrime(person, LawType.非法侵占土地, 0.01f + economicModifier + GetNobleCrimeModifier(person), null)) return true;
        if (TryAutoCrime(person, LawType.隐瞒田亩, 0.015f + economicModifier, null)) return true;
        if (TryAutoCrime(person, LawType.逃避徭役, 0.02f + GetDutyEvasionModifier(person), null)) return true;
        if (TryAutoCrime(person, LawType.违约, 0.015f + deceitModifier, null)) return true;
        if (TryAutoCrime(person, LawType.欺诈交易, 0.018f + deceitModifier + economicModifier * 0.5f, null)) return true;
        if (TryAutoCrime(person, LawType.缺斤少两, 0.012f + deceitModifier, null)) return true;
        if (TryAutoCrime(person, LawType.非法持械, 0.01f + violentModifier, null)) return true;
        if (TryAutoCrime(person, LawType.聚众斗殴, 0.02f + disorderModifier + violentModifier * 0.5f, null)) return true;
        if (TryAutoCrime(person, LawType.扰乱集市, 0.015f + disorderModifier, null)) return true;

        return TryAutoCrime(person, LawType.散布恐慌谣言, 0.02f + deceitModifier + disorderModifier * 0.5f, null);
    }

    // 每年自动查的犯罪按 AutoCrimeScale 压低；计谋里点名的(概率 1)不压。
    // 宽严(见 GetLawStance)：严苛之国人畏法而少犯(最少七成)，宽仁之国多犯(最多一成三)
    private static bool TryAutoCrime(Actor actor, LawType lawType, float chance, Action<LawEnforcementContext> extraPunishment)
    {
        float deterrence = actor?.kingdom != null ? GetLawStance(actor.kingdom).CrimeRateFactor : 1f;
        return TryTriggerProbabilisticLaw(actor, lawType, chance * AutoCrimeScale * deterrence, extraPunishment);
    }

    // 同上，按人：有实体的照实体；没有实体的掷中了记进族谱(归哪国管按官职所属，见 FactionPeople.KingdomOf)
    private static bool TryAutoCrime(PersonView person, LawType lawType, float chance, Action<LawEnforcementContext> extraPunishment)
    {
        if (person.Body != null) return TryAutoCrime(person.Body, lawType, chance, extraPunishment);
        Kingdom kingdom = FactionPeople.KingdomOf(person);
        if (kingdom == null || !kingdom.HasLaw(lawType)) return false;
        float finalChance = Mathf.Clamp01(chance * AutoCrimeScale * GetLawStance(kingdom).CrimeRateFactor);
        if (finalChance <= 0f || UnityEngine.Random.value > finalChance) return false;
        return RecordCrime(person, lawType);
    }

    public static bool TryTriggerProbabilisticLaw(this Actor actor, LawType lawType, float chance,
        Action<LawEnforcementContext> extraPunishment)
    {
        var kingdom = actor?.kingdom;
        if (kingdom == null) return false;
        if (!kingdom.HasLaw(lawType)) return false;

        float finalChance = Mathf.Clamp01(chance);
        if (finalChance <= 0f) return false;
        if (UnityEngine.Random.value > finalChance) return false;

        return RecordCrime(actor, lawType);
    }

    // amount：这回贪墨的数目，记进这桩罪的赃额(同一罪名二十年内未发的旧案只累计赃额，不另立案)
    public static bool RecordCrime(this Actor actor, LawType lawType, int amount = 0)
    {
        if (actor == null || actor.isRekt()) return false;
        var kingdom = actor.kingdom;
        if (kingdom == null || !CanEnforceLawInEmpireScope(actor, kingdom)) return false;
        if (!kingdom.HasLaw(lawType)) return false;

        if (actor.IsRulerPerson())
        {
            actor.AddTyrantValue(10);
            return true;
        }

        actor.CheckSpecificClan(false);
        PersonalClanIdentity identity = actor.GetPersonalIdentity();
        if (identity == null) return false;
        // 保释期间再犯：取保作废(见 EmpireLawSystem.Divine)
        BreakBail(actor, identity);
        return AppendCrime(identity, kingdom, lawType, amount);
    }

    // 记罪(按人物)：有实体的照实体记；虚拟族人记在族谱上，管辖按所在城现在的国
    public static bool RecordCrime(PersonView person, LawType lawType, int amount = 0)
    {
        if (person.Body != null) return person.Body.RecordCrime(lawType, amount);
        PersonalClanIdentity identity = person.Identity;
        if (!person.Alive || identity == null) return false;
        Kingdom kingdom = person.Kingdom;
        if (kingdom == null || !CanEnforceLawInEmpireScope(person, kingdom) || !kingdom.HasLaw(lawType)) return false;
        if (identity.law_bail != null && !identity.law_bail.revoked)
        {
            identity.law_bail.revoked = true;
            TranslateHelper.LogEventOnly(string.Format(LM.Get("law_bail_revoked_log"), person.Name), kingdom);
        }
        return AppendCrime(identity, kingdom, lawType, amount);
    }

    // 记进族谱的未发之罪：同一罪名二十年内未发的旧案只累计赃额，不另立案
    private static bool AppendCrime(PersonalClanIdentity identity, Kingdom kingdom, LawType lawType, int amount)
    {
        CleanupCrimeRecords(identity);
        List<CrimeRecord> records = identity.crime_records;
        if (records == null)
        {
            records = new List<CrimeRecord>();
            identity.crime_records = records;
        }

        for (int i = 0; i < records.Count; i++)
        {
            CrimeRecord existing = records[i];
            if (existing == null || existing.resolved) continue;
            if (existing.law_type != (int)lawType) continue;
            if (!InJurisdiction(existing, kingdom)) continue;
            if (existing.crime_timestamp > 0 && Date.getYearsSince(existing.crime_timestamp) < 20f)
            {
                if (amount > 0) existing.amount += amount;
                return false;
            }
        }

        double now = World.world.getCurWorldTime();
        CrimeRecord record = new CrimeRecord
        {
            law_type = (int)lawType,
            kingdom_id = kingdom.getID(),
            // 不在帝国里的国家记 -1(按国论处，见 InJurisdiction)
            empire_id = kingdom.IsInEmpire() ? kingdom.GetEmpireID() : -1L,
            crime_timestamp = now,
            crime_date = Date.getDate(now),
            amount = Math.Max(0, amount)
        };
        records.Add(record);
        return true;
    }

    // 赃款记到这人本国尚未发觉的同一罪名的旧案上(没有旧案返回 false，由调用方另行立案)
    public static bool AddCrimeAmount(Actor actor, LawType lawType, int amount)
    {
        if (amount <= 0 || actor == null || actor.isRekt() || actor.IsRulerPerson()) return false;
        PersonalClanIdentity identity = actor.GetPersonalIdentity();
        Kingdom kingdom = actor.kingdom;
        if (identity?.crime_records == null || kingdom == null) return false;
        foreach (CrimeRecord record in identity.crime_records)
        {
            if (record == null || record.resolved || record.law_type != (int)lawType || !InJurisdiction(record, kingdom)) continue;
            record.amount += amount;
            return true;
        }
        return false;
    }

    // 同上，按人(纯净地图下的纯数据城主)：有实体的照实体；没有实体的记在族谱的未发之罪上，管辖按所在城现在的国(同 RecordCrime(PersonView))
    public static bool AddCrimeAmount(PersonView person, LawType lawType, int amount)
    {
        if (person.Body != null) return AddCrimeAmount(person.Body, lawType, amount);
        if (amount <= 0 || !person.Alive) return false;
        PersonalClanIdentity identity = person.Identity;
        Kingdom kingdom = person.Kingdom;
        if (identity?.crime_records == null || kingdom == null) return false;
        foreach (CrimeRecord record in identity.crime_records)
        {
            if (record == null || record.resolved || record.law_type != (int)lawType || !InJurisdiction(record, kingdom)) continue;
            record.amount += amount;
            return true;
        }
        return false;
    }

    public static CrimeRecord GetResolvableCrimeRecord(Actor actor, Kingdom kingdom)
    {
        if (actor == null || actor.isRekt() || kingdom == null)
        {
            return null;
        }

        PersonalClanIdentity identity = actor.GetPersonalIdentity();
        if (identity == null)
        {
            return null;
        }

        CleanupCrimeRecords(identity);
        if (identity.crime_records == null || identity.crime_records.Count <= 0)
        {
            return null;
        }

        for (int i = 0; i < identity.crime_records.Count; i++)
        {
            CrimeRecord record = identity.crime_records[i];
            if (record == null || record.resolved) continue;
            if (!InJurisdiction(record, kingdom)) continue;
            if (!CanResolveCrimeRecord(actor, kingdom, record)) continue;
            return record;
        }

        return null;
    }

    public static bool HasResolvableCrimeRecord(Actor actor, Kingdom kingdom)
    {
        return GetResolvableCrimeRecord(actor, kingdom) != null;
    }

    public static string GetResolvableCrimeName(Actor actor, Kingdom kingdom)
    {
        CrimeRecord record = GetResolvableCrimeRecord(actor, kingdom);
        if (record == null)
        {
            return null;
        }

        return GetLawName((LawType)record.law_type);
    }

    public static LawEnforcementContext TryEnforceCrimeForClaim(Actor actor, Kingdom kingdom)
    {
        if (actor == null || actor.isRekt() || kingdom == null)
        {
            return null;
        }

        CrimeRecord record = GetResolvableCrimeRecord(actor, kingdom);
        if (record == null)
        {
            return null;
        }

        record.discovered = true;
        record.discovered_timestamp = World.world.getCurWorldTime();
        record.discovered_date = Date.getDate(record.discovered_timestamp);

        LawType lawType = (LawType)record.law_type;
        string lawName = GetLawName(lawType);

        LawEnforcementContext context = TryEnforceLaw(actor, lawType, kingdom, ApplyRecordedOptionalPunishments, record.crime_date,
            record.amount);
        if (context != null)
        {
            if (context.AppliedPunishments != null && context.AppliedPunishments.Any(p =>
                    p == PunishmentLevel.剥夺官职 || p == PunishmentLevel.剥夺爵位))
            {
                TranslateHelper.LogTemporaryFactionOfficialFall(kingdom.GetEmpire(), actor, lawName);
            }
            record.resolved = true;
        }

        return context;
    }

    private static bool TryDetectRecordedCrime(Actor actor, Kingdom kingdom)
    {
        if (actor == null || kingdom == null) return false;
        if (!ShouldAutoCheckCrimeActor(actor)) return false;

        PersonalClanIdentity identity = actor.GetPersonalIdentity();
        if (identity == null || identity.crime_records == null || identity.crime_records.Count <= 0)
        {
            return false;
        }

        CleanupCrimeRecords(identity);

        for (int i = 0; i < identity.crime_records.Count; i++)
        {
            CrimeRecord record = identity.crime_records[i];
            if (record == null || record.resolved) continue;
            if (!InJurisdiction(record, kingdom)) continue;
            if (!CanResolveCrimeRecord(actor, kingdom, record)) continue;
            if (UnityEngine.Random.value > GetCrimeDiscoveryChance(actor, kingdom)) continue;

            record.discovered = true;
            record.discovered_timestamp = World.world.getCurWorldTime();
            record.discovered_date = Date.getDate(record.discovered_timestamp);

            LawType lawType = (LawType)record.law_type;
            LawEnforcementContext context = TryEnforceLaw(actor, lawType, kingdom, ApplyRecordedOptionalPunishments, record.crime_date,
                record.amount);
            if (context != null)
            {
                record.resolved = true;
                return true;
            }
        }

        CleanupCrimeRecords(identity);
        return false;
    }

    // 同上，没有实体的(纯净地图下的纯数据城主)：未发之罪记在族谱上，查出的机会同实体(见 VirtualDiscoveryChance)。
    // "过于强大"是诸侯君主的罪(君主都有实体)，这里不会有，跳过
    private static bool TryDetectRecordedCrime(PersonView person, Kingdom kingdom)
    {
        if (person.Body != null) return TryDetectRecordedCrime(person.Body, kingdom);
        PersonalClanIdentity identity = person.Identity;
        if (kingdom == null || identity?.crime_records == null || identity.crime_records.Count <= 0) return false;

        CleanupCrimeRecords(identity);

        for (int i = 0; i < identity.crime_records.Count; i++)
        {
            CrimeRecord record = identity.crime_records[i];
            if (record == null || record.resolved || (LawType)record.law_type == LawType.过于强大) continue;
            if (!InJurisdiction(record, kingdom)) continue;
            if (UnityEngine.Random.value > VirtualDiscoveryChance(person, kingdom)) continue;

            record.discovered = true;
            record.discovered_timestamp = World.world.getCurWorldTime();
            record.discovered_date = Date.getDate(record.discovered_timestamp);

            LawEnforcementContext context = TryEnforceLaw(person, (LawType)record.law_type, kingdom, ApplyRecordedOptionalPunishments,
                record.crime_date, record.amount);
            if (context != null)
            {
                record.resolved = true;
                return true;
            }
        }

        CleanupCrimeRecords(identity);
        return false;
    }

    // 未发之罪被查出的机会(同 GetDiscoveryChanceInfo，按人)：犯人智谋定底数，乘本国司法、吏治(本国与所在城的腐败率各半)、
    // 身份(宗室、爵位封号、名望)；身份按族谱与扩展数据读
    private static float VirtualDiscoveryChance(PersonView person, Kingdom kingdom)
    {
        int intelligence = Mathf.Clamp(person.Stat("intelligence"), 0, 40);
        float chance = Mathf.Clamp(0.45f - intelligence / 40f * 0.30f, 0.05f, 0.45f);
        if (kingdom != null && !kingdom.isRekt())
        {
            chance *= GetJudicialStrength(kingdom).Factor;
            double rate = CorruptionRules.Bound(kingdom.GetCorruptionRate());
            City city = person.City;
            if (city != null && !city.isRekt() && city.kingdom == kingdom)
                rate = rate * 0.5d + CorruptionRules.Bound(city.GetCorruptionRate()) * 0.5d;
            chance *= Mathf.Clamp(1.1f - 0.5f * (float)rate, 0.6f, 1.1f);
            float standing = IsRoyalKin(person, kingdom) ? 0.7f : 1f;
            int peerage = (int)VirtualPeerage(person.Identity);
            standing *= peerage >= (int)PeeragesLevel.peerages_3 ? 0.8f
                : peerage > (int)PeeragesLevel.peerages_6 || VirtualHasTitle(person.Identity) ? 0.9f
                : 1f;
            int renown = person.Renown;
            standing *= renown >= 300 ? 0.8f : renown >= 120 ? 0.9f : 1f;
            chance *= Mathf.Max(MinStandingFactor, standing);
        }
        return Mathf.Clamp(chance, MinDiscovery, MaxDiscovery);
    }

    private static bool ShouldAutoCheckCrimeActor(Actor actor)
    {
        if (actor == null || actor.isRekt() || !actor.isAlive() || !actor.isAdult())
        {
            return false;
        }

        if (actor.IsEmperorPerson())
        {
            return false;
        }

        return actor.isOfficer() || actor.IsOnOffice() || actor.GetOffice() != null || actor.IsRulerPerson() || actor.HasTitle() || actor.isCityLeader();
    }

    // 同上，按人(纯净地图下的纯数据城主)：做官的、在任的(城主任着城官职)、有封号的
    private static bool ShouldAutoCheckCrime(PersonView person)
    {
        if (person.Body != null) return ShouldAutoCheckCrimeActor(person.Body);
        if (!person.Alive || !person.Adult) return false;
        return person.IsOfficer() || person.InOffice || person.IsCityLeader || VirtualHasTitle(person.Identity);
    }

    private static void CleanupCrimeRecords(PersonalClanIdentity identity)
    {
        if (identity == null)
        {
            return;
        }

        if (identity.crime_records == null)
        {
            identity.crime_records = new List<CrimeRecord>();
            return;
        }

        // 结了的、二十年没发觉的、大赦以前犯下的寻常罪(十恶除外)都不再追究
        identity.crime_records.RemoveAll(delegate(CrimeRecord record)
        {
            if (record == null) return true;
            if (record.resolved) return true;
            if (record.crime_timestamp > 0 && Date.getYearsSince(record.crime_timestamp) >= 20f) return true;
            return PardonedByAmnesty(record);
        });
    }

    private static bool CanResolveCrimeRecord(Actor actor, Kingdom kingdom, CrimeRecord record)
    {
        if (actor == null || kingdom == null || record == null) return false;
        if (!CanEnforceLawInEmpireScope(actor, kingdom)) return false;

        LawType lawType = (LawType)record.law_type;
        if (lawType == LawType.过于强大)
        {
            Empire empire = kingdom.GetEmpire();
            if (empire == null || empire.isRekt() || empire.IsArchived()) return false;
            if (kingdom == empire.CoreKingdom) return false;
            if (kingdom.countTotalWarriors() * 2 < empire.countWarriors()) return false;

            PersonView emperor = empire.EmperorPerson;
            int emperorInfluence = emperor.Renown;
            int actorInfluence = actor.data?.renown ?? 0;
            return emperor.Exists && emperorInfluence > actorInfluence && actorInfluence > 0;
        }

        return true;
    }

    private static void ApplyRecordedOptionalPunishments(LawEnforcementContext context)
    {
        if (context == null) return;

        switch (context.LawType)
        {
            case LawType.贪污:
            case LawType.受贿:
            case LawType.买官:
            case LawType.卖官:
            case LawType.滥用职权:
                ApplyOptionalPeerageRemoval(context);
                break;
            case LawType.过于强大:
                ConsumeMercenaryOvermightyInfluence(context);
                break;
        }
    }

    private static void ApplyOptionalPeerageRemoval(LawEnforcementContext context)
    {
        Actor actor = context != null ? context.Actor : null;
        // 虚拟族人的爵位、封号看扩展数据与族谱快照(见 VirtualPeerage)
        bool noble = context?.Virtual == true
            ? VirtualPeerage(context.Identity) != PeeragesLevel.peerages_6 || VirtualHasTitle(context.Identity)
            : actor != null && (actor.HasTitle() || actor.GetPeeragesLevel() != PeeragesLevel.peerages_6);
        if (noble)
        {
            // 量刑天平减到三等：免削爵(见 EmpireLawSystem.ApplyScale)
            if (context.SparePeerage)
            {
                if (!context.Notes.Contains("law_note_spare_peerage")) context.Notes.Add("law_note_spare_peerage");
                return;
            }
            TryApplyOptionalPunishment(context, PunishmentLevel.剥夺爵位);
        }
    }

    private static void ConsumeMercenaryOvermightyInfluence(LawEnforcementContext context)
    {
        if (context == null || context.Kingdom == null || context.Actor == null) return;

        Empire empire = context.Kingdom.GetEmpire();
        // 皇帝的名望按人扣(没有实体的皇帝扣在人物表上，见 PersonView.AddRenown)
        PersonView emperor = empire == null ? default : empire.EmperorPerson;
        if (!emperor.Exists || context.Actor.data == null) return;

        int cost = context.Actor.data.renown;
        if (cost <= 0) return;
        if (emperor.Renown < cost) return;

        emperor.AddRenown(-cost);
    }

    // 犯罪倾向(实体与纯数据人同一口径，见 TryOfficialCrimes)：特质、钱、才干按人物视图读——有实体的读实体(同以前)，
    // 没有实体的读人物表与族谱
    private static float GetEconomicCrimeModifier(PersonView person)
    {
        float chance = 0f;
        if (HasAnyTrait(person, "greedy", "deceitful", "evil", "ambitious")) chance += 0.04f;
        if (HasAnyTrait(person, "honest", "content", "wise")) chance -= 0.02f;
        if (person.Money > 150) chance += 0.015f;
        if (person.Stat("stewardship") >= 10) chance += 0.01f;
        return chance;
    }

    private static float GetAuthorityCrimeModifier(PersonView person)
    {
        float chance = 0f;
        if (HasAnyTrait(person, "ambitious", "evil", "deceitful")) chance += 0.05f;
        if (HasAnyTrait(person, "content", "honest")) chance -= 0.015f;
        if (person.Stat("stewardship") >= 8 || person.Stat("intelligence") >= 8) chance += 0.01f;
        return chance;
    }

    private static float GetNeglectCrimeModifier(PersonView person)
    {
        float chance = 0f;
        if (HasAnyTrait(person, "lazy", "stupid", "madness")) chance += 0.05f;
        if (HasAnyTrait(person, "wise", "honest")) chance -= 0.02f;
        return chance;
    }

    private static float GetViolentCrimeModifier(PersonView person)
    {
        float chance = 0f;
        if (HasAnyTrait(person, "evil", "bloodlust", "madness")) chance += 0.04f;
        if (person.Stat("warfare") >= 10) chance += 0.01f;
        if (HasAnyTrait(person, "pacifist")) chance -= 0.02f;
        return chance;
    }

    private static float GetDeceitCrimeModifier(PersonView person)
    {
        float chance = 0f;
        if (HasAnyTrait(person, "deceitful", "greedy", "evil")) chance += 0.04f;
        if (person.Stat("intelligence") >= 10) chance += 0.01f;
        if (HasAnyTrait(person, "honest")) chance -= 0.02f;
        return chance;
    }

    private static float GetDisorderCrimeModifier(PersonView person)
    {
        float chance = 0f;
        if (HasAnyTrait(person, "evil", "madness", "deceitful")) chance += 0.03f;
        if (HasAnyTrait(person, "wise", "pacifist")) chance -= 0.015f;
        return chance;
    }

    // 封号、贵族、君主：有实体的照实体；没有实体的看扩展数据与族谱快照的封号、爵位(见 VirtualHasTitle、VirtualPeerage)
    private static float GetNobleCrimeModifier(PersonView person)
    {
        Actor actor = person.Body;
        if (actor != null) return actor.HasTitle() || actor.isNoble() || actor.IsRulerPerson() ? 0.015f : 0f;
        if (!person.Alive) return 0f;
        return VirtualHasTitle(person.Identity) || VirtualPeerage(person.Identity) != PeeragesLevel.peerages_6 ? 0.015f : 0f;
    }

    private static float GetDutyEvasionModifier(PersonView person)
    {
        float chance = 0f;
        if (HasAnyTrait(person, "lazy", "pacifist")) chance += 0.03f;
        if (HasAnyTrait(person, "honest")) chance -= 0.015f;
        return chance;
    }

    private static float GetMilitaryCrimeModifier(PersonView person)
    {
        float chance = 0f;
        if (HasAnyTrait(person, "ambitious", "evil", "deceitful")) chance += 0.03f;
        if (person.Stat("warfare") >= 10) chance += 0.015f;
        return chance;
    }

    private static bool HasAnyTrait(PersonView person, params string[] traitIds)
    {
        if (!person.Exists || traitIds == null) return false;
        for (int i = 0; i < traitIds.Length; i++)
            if (!string.IsNullOrEmpty(traitIds[i]) && person.HasTrait(traitIds[i])) return true;
        return false;
    }

    private static bool HasAnyTrait(Actor actor, params string[] traitIds)
    {
        if (actor == null || traitIds == null) return false;
        for (int i = 0; i < traitIds.Length; i++)
        {
            string traitId = traitIds[i];
            if (!string.IsNullOrEmpty(traitId) && actor.hasTrait(traitId))
            {
                return true;
            }
        }
        return false;
    }

    public static bool ApplyPunishment(LawEnforcementContext context, PunishmentLevel punishment)
    {
        // 虚拟族人另走一路(见 ApplyVirtualPunishment)；地图上的人照旧
        if (context?.Virtual == true) return ApplyVirtualPunishment(context, punishment);
        if (context == null || !CanEnforceLawInEmpireScope(context.Actor, context.Kingdom)) return false;
        switch (punishment)
        {
            case PunishmentLevel.无罪:
                return false;
            case PunishmentLevel.罚金:
                return ApplyFine(context);
            case PunishmentLevel.笞刑:
                return ApplyCaning(context.Actor, 60);
            case PunishmentLevel.杖刑:
                return ApplyCaning(context.Actor, 20);
            case PunishmentLevel.监禁:
                return ApplyImprisonment(context);
            case PunishmentLevel.流放:
                return ApplyExile(context);
            case PunishmentLevel.没收财产:
                return ApplyConfiscateProperty(context.Actor);
            case PunishmentLevel.剥夺爵位:
                // 宗人府议处：皇室削爵改降一等(见 ApplyScale)
                return context.DemotePeerage ? ApplyDemotePeerage(context.Actor) : ApplyStripPeerage(context.Actor);
            case PunishmentLevel.剥夺官职:
                return ApplyStripOffice(context);
            case PunishmentLevel.死刑:
                return ApplyDeathPenalty(context, false);
            case PunishmentLevel.夷三族:
                return ApplyDeathPenalty(context, true);
            default:
                return false;
        }
    }

    // 罚金按家资(2026-11 起，以前一律 50)：家资的两成，宽严增减，至少 FineFloor(家资不够就罚光)
    public const int FineFloor = 30;
    private const float FineShare = 0.2f;

    private static bool ApplyFine(LawEnforcementContext context)
    {
        Actor actor = context?.Actor;
        if (actor == null || actor.isRekt()) return false;
        int amount = FineAmount(actor, context.Kingdom);
        if (amount > 0) actor.addMoney(-amount);
        context.FinePaid += amount;
        return true;
    }

    public static int FineAmount(Actor actor, Kingdom kingdom)
    {
        if (actor == null) return 0;
        return FineAmount(actor.money, kingdom);
    }

    // 按家资算罚金(虚拟族人按钱包，见 ApplyVirtualPunishment)
    public static int FineAmount(int wealth, Kingdom kingdom)
    {
        int money = Math.Max(0, wealth);
        float factor = kingdom != null ? GetLawStance(kingdom).FineFactor : 1f;
        int amount = Math.Max(FineFloor, Mathf.RoundToInt(money * FineShare * factor));
        return Math.Min(amount, money);
    }

    private static bool ApplyCaning(Actor actor, int remainingHealth)
    {
        if (actor == null || actor.isRekt()) return false;
        if (remainingHealth < 0)
        {
            remainingHealth = 0;
        }
        actor.setHealth(remainingHealth);
        return true;
    }

    // 下狱：去官(不禁子孙出仕)，按刑期收押(见 Imprison)：在押期间不得出任官职，刑满或大赦释放。
    // 以前挂 death_mark、加死亡率，死亡率没有地方读，等于只挂个标记
    private static bool ApplyImprisonment(LawEnforcementContext context)
    {
        Actor actor = context?.Actor;
        if (actor == null || actor.isRekt()) return false;
        ApplyStripOffice(new LawEnforcementContext
        {
            Actor = actor,
            Kingdom = context.Kingdom,
            Law = new Law()
        });
        Imprison(context);
        return true;
    }

    private static bool ApplyExile(LawEnforcementContext context)
    {
        Actor actor = context != null ? context.Actor : null;
        if (actor == null || actor.isRekt()) return false;

        Kingdom kingdom = context != null ? context.Kingdom : actor.kingdom;
        ApplyStripOffice(new LawEnforcementContext
        {
            Actor = actor,
            Kingdom = kingdom,
            Law = new Law()
        });
        actor.RemoveFaction();

        City exileCity = kingdom != null ? kingdom.FindExileCity() : null;
        if (exileCity == null || exileCity.isRekt())
        {
            return false;
        }

        actor.joinCity(exileCity);
        return true;
    }

    private static bool ApplyConfiscateProperty(Actor actor)
    {
        if (actor == null || actor.isRekt()) return false;
        actor.addMoney(-actor.money);
        return true;
    }

    private static bool ApplyStripPeerage(Actor actor)
    {
        if (actor == null || actor.isRekt()) return false;

        bool changed = false;
        if (actor.GetPeeragesLevel() != PeeragesLevel.peerages_6)
        {
            actor.SetPeeragesLevel(PeeragesLevel.peerages_6);
            changed = true;
        }

        if (actor.HasTitle())
        {
            actor.ClearTitle();
            changed = true;
        }

        return changed;
    }

    // 降爵：爵位降一等(无爵的不动)
    private static bool ApplyDemotePeerage(Actor actor)
    {
        if (actor == null || actor.isRekt()) return false;
        PeeragesLevel level = actor.GetPeeragesLevel();
        if (level == PeeragesLevel.peerages_6) return false;
        actor.SetPeeragesLevel((PeeragesLevel)Math.Max((int)PeeragesLevel.peerages_6, (int)level - 1));
        return true;
    }

    private static bool ApplyStripOffice(LawEnforcementContext context)
    {
        Actor actor = context != null ? context.Actor : null;
        Kingdom kingdom = context != null ? context.Kingdom : null;
        if (actor == null || actor.isRekt()) return false;

        bool changed = false;
        // 在位的君主(君主改纯数据的国，他的"官职"就是君位)：罢官不动君位——以前(原版 king)这里卸的只是官职这个影子，
        // 下一轮照 king 写回，君位不动；废立另有其路(KingdomRulers.Vacate)。株连禁锢照旧
        bool reigning = KingdomRulers.OnDataThrone(PersonView.Of(actor));
        OfficeObject actorOffice = reigning ? null : actor.GetOffice();
        if (actorOffice != null)
        {
            actorOffice.RemoveActor();
            changed = true;
        }

        if (!reigning && actor.HasOfficeIdentity() && actor.GetIdentity() != null && actor.GetIdentity().HasOffice())
        {
            actor.GetIdentity().RemoveOffice();
            changed = true;
        }

        OfficeObject localOffice = kingdom != null && !reigning ? kingdom.GetOffice() : null;
        if (localOffice != null && localOffice.actor_id == actor.getID())
        {
            localOffice.RemoveActor();
            changed = true;
        }

        // 皇室罢官不禁锢子孙(子孙是皇位所系，见 ApplyScale)
        if (context != null && context.Law != null && context.Law.AffectDescendants && kingdom != null && !context.NoDescendantBan)
        {
            // 帝国之内禁锢于本帝国；不在帝国里的国家禁锢于本国(见 IsBarredFromOffice)
            if (kingdom.IsInEmpire()) actor.BanFromOffice(kingdom.GetEmpireID());
            else BanFromKingdomOffice(actor, kingdom);
            changed = true;
        }

        return changed;
    }

    // 死刑只杀本人；夷三族连子女、配偶一起(以前死刑也连坐子女和配偶，和夷三族一样)。
    // 以前只挂 death_mark、加死亡率，死亡率没有地方读；现在登记死因后当场处死(写进生平，见 BiographySystem.Kill)。
    // 监斩的是本朝君主(帝国之内是天子)；没杀成(穿越者的护体之类)不算施刑
    private static bool ApplyDeathPenalty(LawEnforcementContext context, bool kin)
    {
        Actor actor = context?.Actor;
        if (actor == null || actor.isRekt() || !actor.isAlive()) return false;
        Kingdom kingdom = context.Kingdom;
        Actor judge = RealmRuler(kingdom);
        if (judge == actor) judge = null;
        string lawName = GetLawName(context.LawType);
        int killed = 0;
        if (kin)
        {
            string kinCause = string.Format(LM.Get("death_cause_law_kin"), actor.getName());
            var kinfolk = new List<Actor>();
            foreach (Actor child in actor.getChildren() ?? Enumerable.Empty<Actor>())
                if (child != null && !child.isRekt() && child.isAlive()) kinfolk.Add(child);
            if (actor.lover != null && !actor.lover.isRekt() && actor.lover.isAlive()) kinfolk.Add(actor.lover);
            // 子女、配偶是虚拟族人的(纯净地图下多是这样，以前族诛漏掉、族谱上照旧在世)：按族谱一并处死，
            // 照常记生平、分家产，不落成(见 VirtualGenealogySystem.Kill)
            PersonalClanIdentity self = actor.GetPersonalIdentity();
            var virtualKin = KinRoster.Children(actor).Where(KinRoster.Virtual).ToList();
            PersonalClanIdentity spouse = self != null && self.lover.identity > 0 ? SpecificClanManager.getPerson(self.lover.identity) : null;
            if (KinRoster.Virtual(spouse)) virtualKin.Add(spouse);
            foreach (PersonalClanIdentity relative in virtualKin)
            {
                VirtualGenealogySystem.Kill(relative, kinCause, killer: PersonView.Of(judge), executed: true);
                if (!relative.is_alive) killed++;
            }
            foreach (Actor relative in kinfolk)
            {
                BiographySystem.Kill(relative, kinCause, judge, executed: true);
                if (relative.isRekt() || !relative.isAlive()) killed++;
            }
        }
        BiographySystem.Kill(actor, string.Format(LM.Get("death_cause_law_execution"), lawName), judge, executed: true);
        bool died = actor.isRekt() || !actor.isAlive();
        if (died) killed++;
        if (killed > 0) OnExecutions(context, killed, kin);
        return died;
    }

    #region 虚拟族人的施刑

    // 虚拟族人(族谱在世、地图上没有实体)的施刑(2026-12-01 用户定"神力判罪也能判虚拟族人")，各刑对着实体那一路：
    //   · 罚金：照家资算(同 FineAmount)，从钱包扣；没收财产：钱包清空(同原版抄家，钱不入库，贪墨类由追赃整吏治入库)；
    //   · 笞、杖：伤身的刑，判词已写进生平(见 RecordSentenceHistory)，不另施；
    //   · 监禁：照族谱收押(同 Imprison)；流放：所在城改为流放之地(PersonView.MoveTo)；
    //   · 削爵：清扩展数据与族谱快照里的爵位、封号；宗人府议处的降一等同理；
    //   · 罢官：并回人口时已卸任(见 PersonExtras.Shed)，没有官可罢；律文株连子孙的照记禁锢(记在族谱上，见 OfficeBans)；
    //   · 死刑：按族谱处死(VirtualGenealogySystem.Kill)；夷三族连子女、配偶，地图上的亲属照常处死、虚拟的按族谱处死
    private static bool ApplyVirtualPunishment(LawEnforcementContext context, PunishmentLevel punishment)
    {
        PersonView person = context.Person;
        if (!IsVirtualSubject(person) || context.Kingdom == null || context.Kingdom.isRekt()) return false;
        if (!context.JurisdictionHeld && !CanEnforceLawInEmpireScope(person, context.Kingdom)) return false;
        switch (punishment)
        {
            case PunishmentLevel.罚金:
            {
                int amount = FineAmount(VirtualCash(person), context.Kingdom);
                if (amount > 0) person.AddMoney(-amount);
                context.FinePaid += amount;
                return true;
            }
            case PunishmentLevel.笞刑:
            case PunishmentLevel.杖刑:
                return true;
            case PunishmentLevel.监禁:
                // 下狱去官(同 ApplyImprisonment：不禁子孙出仕)，再收押(在押不得出任官职，见 IsBarredFromOffice)。
                // 纯净地图下的数据官员也在任：照样罢官、出阁
                VirtualDismiss(person, context.Kingdom);
                Imprison(context);
                return true;
            case PunishmentLevel.流放:
            {
                // 同 ApplyExile：去官(不禁子孙)、出派，再迁到流放之地
                VirtualDismiss(person, context.Kingdom);
                FactionPeople.Leave(person);
                City exileCity = context.Kingdom?.FindExileCity();
                if (exileCity == null || exileCity.isRekt()) return false;
                person.MoveTo(exileCity);
                return true;
            }
            case PunishmentLevel.没收财产:
            {
                int cash = VirtualCash(person);
                if (cash > 0) person.AddMoney(-cash);
                return true;
            }
            case PunishmentLevel.剥夺爵位:
                // 宗人府议处：皇室削爵改降一等(见 ApplyScale)
                return context.DemotePeerage ? VirtualDemotePeerage(context.Identity) : VirtualStripPeerage(context.Identity);
            case PunishmentLevel.剥夺官职:
                return VirtualStripOffice(context);
            case PunishmentLevel.死刑:
                return VirtualDeathPenalty(context, false);
            case PunishmentLevel.夷三族:
                return VirtualDeathPenalty(context, true);
            default:
                return false;
        }
    }

    // 虚拟族人的爵位：扩展数据里留着的(人物编号 = 族谱的 actor_id，见 PersonExtras)；没有扩展数据的(并回人口在扩展数据跟人走之前的旧档)
    // 看族谱快照"文化_peerages_N"(见 PersonalClanIdentity.recordAllInfo)
    public static PeeragesLevel VirtualPeerage(PersonalClanIdentity identity)
    {
        if (identity == null) return PeeragesLevel.peerages_6;
        ActorExtension.ActorExtraData data = PersonExtras.Get(identity.actor_id);
        return data != null ? data.peeragesLevel : SnapshotPeerage(identity.PeeragesLevel);
    }

    // 虚拟族人的封号：扩展数据里的(并回人口时已交出，一般为空)，或族谱快照记下的封号名(族谱上的人照快照判，同 PersonView.OnOffice 看官名)
    public static bool VirtualHasTitle(PersonalClanIdentity identity)
    {
        if (identity == null) return false;
        ActorExtension.ActorExtraData data = PersonExtras.Get(identity.actor_id);
        return data?.owned_title?.Count > 0 || identity.ownedTitleNames?.Count > 0;
    }

    private const string PeerageSnapshotMark = "peerages_";

    internal static PeeragesLevel SnapshotPeerage(string snapshot)
    {
        if (string.IsNullOrEmpty(snapshot)) return PeeragesLevel.peerages_6;
        int at = snapshot.LastIndexOf(PeerageSnapshotMark, StringComparison.Ordinal);
        return at >= 0 && Enum.TryParse(snapshot.Substring(at), out PeeragesLevel level) && Enum.IsDefined(typeof(PeeragesLevel), level)
            ? level
            : PeeragesLevel.peerages_6;
    }

    // 族谱快照里的爵位改成 level(格式同 recordAllInfo："文化_peerages_N")；没记过、又改成无爵的不动。返回改了没有
    internal static bool SetSnapshotPeerage(PersonalClanIdentity identity, PeeragesLevel level)
    {
        string snapshot = identity.PeeragesLevel ?? "";
        if (snapshot.Length == 0 && level == PeeragesLevel.peerages_6) return false;
        if (snapshot.Length > 0 && SnapshotPeerage(snapshot) == level) return false;
        int at = snapshot.LastIndexOf(PeerageSnapshotMark, StringComparison.Ordinal);
        string prefix = at >= 0 ? snapshot.Substring(0, at) : (identity.culture ?? "") + "_";
        identity.PeeragesLevel = prefix + level;
        return true;
    }

    // 削爵(同 ApplyStripPeerage)：爵位归无、封号清掉——扩展数据与族谱快照两处
    private static bool VirtualStripPeerage(PersonalClanIdentity identity)
    {
        if (identity == null) return false;
        bool changed = false;
        ActorExtension.ActorExtraData data = PersonExtras.Get(identity.actor_id);
        if (data != null)
        {
            if (data.peeragesLevel != PeeragesLevel.peerages_6)
            {
                data.peeragesLevel = PeeragesLevel.peerages_6;
                changed = true;
            }
            if (data.owned_title?.Count > 0)
            {
                data.owned_title.Clear();
                data.want_acuired_title?.Clear();
                changed = true;
            }
        }
        if (SetSnapshotPeerage(identity, PeeragesLevel.peerages_6)) changed = true;
        if (identity.ownedTitleNames?.Count > 0)
        {
            identity.ownedTitleNames.Clear();
            changed = true;
        }
        return changed;
    }

    // 降爵(同 ApplyDemotePeerage)：爵位降一等(无爵的不动)，扩展数据与族谱快照两处
    private static bool VirtualDemotePeerage(PersonalClanIdentity identity)
    {
        if (identity == null) return false;
        PeeragesLevel level = VirtualPeerage(identity);
        if (level == PeeragesLevel.peerages_6) return false;
        PeeragesLevel lower = (PeeragesLevel)Math.Max((int)PeeragesLevel.peerages_6, (int)level - 1);
        ActorExtension.ActorExtraData data = PersonExtras.Get(identity.actor_id);
        if (data != null) data.peeragesLevel = lower;
        SetSnapshotPeerage(identity, lower);
        return true;
    }

    // 罢官(同 ApplyStripOffice)：纯净地图下的数据官员在任(官职表、扩展数据记着)，照样去官、出阁(见 VirtualDismiss)；
    // 律文株连子孙的(AffectDescendants，皇室除外)照记禁锢，记在族谱上——帝国之内禁锢于本帝国，不在帝国里的禁锢于本国
    // (子孙按族谱往上查，见 OfficeBans、IsBarredFromOffice)
    private static bool VirtualStripOffice(LawEnforcementContext context)
    {
        PersonalClanIdentity identity = context?.Identity;
        Kingdom kingdom = context?.Kingdom;
        bool changed = context != null && VirtualDismiss(context.Person, kingdom);
        if (identity == null || kingdom == null || context.Law?.AffectDescendants != true || context.NoDescendantBan) return changed;
        if (kingdom.IsInEmpire())
        {
            long empireId = kingdom.GetEmpireID();
            if (empireId < 0) return changed;
            OfficeBans.Add(identity, empireId, kingdom: false);
            return true;
        }
        OfficeBans.Add(identity, kingdom.getID(), kingdom: true);
        LawRealmState state = GetRealmState(kingdom, true);
        if (state != null) state.descendant_bans = true;
        return true;
    }

    // 没有实体的在任官员去官(同实体那一路的 RemoveActor + 官身 RemoveOffice)：官职表上摘掉、官身记不在任，
    // 再出阁(以前当他"不在任"，判了罢官、下狱、流放还照样在任、在阁)。返回去没去成
    private static bool VirtualDismiss(PersonView person, Kingdom kingdom)
    {
        if (!IsVirtualSubject(person) || person.Id <= 0) return false;
        // 在位的君主不因罢官、下狱、流放丢君位(同 ApplyStripOffice；废立走 KingdomRulers.Vacate)
        if (KingdomRulers.OnDataThrone(person)) return false;
        // 出阁要知道他在哪一朝：先按官职所属认(去官后就认不出了)
        Empire court = FactionPeople.EmpireOf(person) ?? kingdom?.GetEmpire();
        bool changed = false;
        OfficeObject office = person.GetOffice();
        if (office != null)
        {
            office.ReleaseVirtualHolder();
            if (person.GetOffice() != null) FactionPeople.Dismiss(person);
            changed = true;
        }
        OfficeIdentity identity = person.GetIdentity();
        // 官身记着的官职已换了人的不动那个官(免得把接任的人摘掉)，只清官身
        if (identity != null && identity.HasOffice() &&
            (!OfficeManager.Offices.TryGetValue(identity.GetOfficeId(), out OfficeObject recorded) || recorded == null ||
             recorded.actor_id == person.Id))
        {
            identity.RemoveOffice();
            changed = true;
        }
        foreach (Empire empire in new[] { court, kingdom?.GetEmpire() }.Distinct())
        {
            if (empire?.data?.CabinetMembers == null || !empire.data.CabinetMembers.Contains(person.Id)) continue;
            empire.RemoveCabinetMember(person);
            changed = true;
        }
        return changed;
    }

    // 处死(同 ApplyDeathPenalty)：死刑只杀本人；夷三族连子女、配偶——地图上的亲属照常处死(监斩的是本朝君主)，
    // 虚拟的按族谱处死。本人按族谱处死，记死因、分家产(见 VirtualGenealogySystem.Kill)
    private static bool VirtualDeathPenalty(LawEnforcementContext context, bool kin)
    {
        PersonalClanIdentity identity = context?.Identity;
        if (!KinRoster.Virtual(identity)) return false;
        string name = !string.IsNullOrEmpty(context.ActorName) ? context.ActorName : identity.name ?? "";
        int killed = 0;
        if (kin)
        {
            Actor judge = RealmRuler(context.Kingdom);
            string kinCause = string.Format(LM.Get("death_cause_law_kin"), name);
            List<PersonalClanIdentity> relatives = KinRoster.Children(identity);
            PersonalClanIdentity spouse = identity.lover.identity > 0 ? SpecificClanManager.getPerson(identity.lover.identity) : null;
            if (spouse != null && spouse.is_alive && relatives.All(relative => relative.id != spouse.id)) relatives.Add(spouse);
            foreach (PersonalClanIdentity relative in relatives)
            {
                if (relative == null || relative.id == identity.id) continue;
                if (KinRoster.OnMap(relative))
                {
                    Actor body = relative._actor;
                    BiographySystem.Kill(body, kinCause, judge, executed: true);
                    if (body.isRekt() || !body.isAlive()) killed++;
                }
                else if (KinRoster.Virtual(relative))
                {
                    VirtualGenealogySystem.Kill(relative, kinCause, killer: PersonView.Of(judge), executed: true);
                    if (!relative.is_alive) killed++;
                }
            }
        }
        VirtualGenealogySystem.Kill(identity, string.Format(LM.Get("death_cause_law_execution"), GetLawName(context.LawType)),
            killer: PersonView.Of(RealmRuler(context.Kingdom)), executed: true);
        bool died = !identity.is_alive;
        if (died) killed++;
        if (killed > 0) OnExecutions(context, killed, kin);
        return died;
    }

    #endregion
}
