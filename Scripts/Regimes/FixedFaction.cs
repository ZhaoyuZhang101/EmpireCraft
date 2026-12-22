using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using NCMS.Extensions;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.Regimes;

public static class FactionManager
{
    [JsonIgnore]
    public static List<TemporaryFactionType> DefaultCountryMind = new()
    {
        TemporaryFactionType.国_打击贪腐
    };
    [JsonIgnore] 
    public static Dictionary<FactionType, List<TemporaryFactionType>> FactionConfig =
        new()
        {
            {
                FactionType.僭主,
                new List<TemporaryFactionType>
                    { TemporaryFactionType.强者继承法, TemporaryFactionType.宗教同化, TemporaryFactionType.索取皇位, TemporaryFactionType.文化同化 }
            },
            {
                FactionType.血脉,
                new List<TemporaryFactionType>
                    { TemporaryFactionType.转世袭, TemporaryFactionType.神授君权, TemporaryFactionType.索取皇位, TemporaryFactionType.文化转化 }
            },
            {
                FactionType.尊王,
                new List<TemporaryFactionType>
                {
                    TemporaryFactionType.削藩, TemporaryFactionType.夺取诸侯开战权, TemporaryFactionType.扩张地盘,
                    TemporaryFactionType.转天朝制度, TemporaryFactionType.索取皇位, TemporaryFactionType.谋求统一,
                    TemporaryFactionType.复辟帝制, TemporaryFactionType.修氏族志, TemporaryFactionType.抑豪强, TemporaryFactionType.文化同化
                }
            },
            {
                FactionType.诸侯,
                new List<TemporaryFactionType>
                    { TemporaryFactionType.分封, TemporaryFactionType.允许诸侯自由开战, TemporaryFactionType.索取皇位, TemporaryFactionType.文化转化 }
            },
            {
                FactionType.中央,
                new List<TemporaryFactionType>
                {
                    TemporaryFactionType.削藩, TemporaryFactionType.夺取诸侯开战权, TemporaryFactionType.扩张地盘,
                    TemporaryFactionType.转天朝制度, TemporaryFactionType.索取皇位, TemporaryFactionType.谋求统一,
                    TemporaryFactionType.恢复世袭皇权, TemporaryFactionType.颁布帝国治安令,
                    TemporaryFactionType.争夺主教叙任权, TemporaryFactionType.抑豪强, TemporaryFactionType.文化同化
                }
            },
            {
                FactionType.自治,
                new List<TemporaryFactionType>
                {
                    TemporaryFactionType.分封, TemporaryFactionType.允许诸侯自由开战,
                    TemporaryFactionType.索取皇位, TemporaryFactionType.颁布金玺诏书,
                    TemporaryFactionType.确认诸侯特权, TemporaryFactionType.文化转化,
                    // 有劫掠传统的文化(维京)由领主出海劫掠(见 ClaimRules.json)
                    TemporaryFactionType.劫掠
                }
            },
            {
                FactionType.攘夷,
                new List<TemporaryFactionType>
                {
                    TemporaryFactionType.对外扩张, TemporaryFactionType.文化同化, TemporaryFactionType.转军府,
                    TemporaryFactionType.谋求统一, TemporaryFactionType.迫使朝贡, TemporaryFactionType.索取皇位
                }
            },
            {
                FactionType.绥靖,
                new List<TemporaryFactionType>
                {
                    TemporaryFactionType.撤销军府, TemporaryFactionType.提供岁币, TemporaryFactionType.割让城池,
                    TemporaryFactionType.削藩, TemporaryFactionType.设置行政区, TemporaryFactionType.开科取士,
                    TemporaryFactionType.推行三省六部, TemporaryFactionType.设立内阁,
                    TemporaryFactionType.索取皇位, TemporaryFactionType.开放党禁, TemporaryFactionType.修氏族志, TemporaryFactionType.文化转化
                }
            },
            {
                FactionType.原始,
                new List<TemporaryFactionType>
                {
                    TemporaryFactionType.索取皇位, TemporaryFactionType.分封, TemporaryFactionType.加强神权, TemporaryFactionType.扩张地盘,
                    // 有劫掠传统的部落(草原、维京)出塞出海劫掠(见 ClaimRules.json)
                    TemporaryFactionType.劫掠
                }
            },
            {
                FactionType.共和,
                new List<TemporaryFactionType>
                {
                    TemporaryFactionType.提高赋税, TemporaryFactionType.提高福利, TemporaryFactionType.清除移民,
                    TemporaryFactionType.缩减金融霸权, TemporaryFactionType.开放党禁, TemporaryFactionType.文化转化
                }
            },
            {
                FactionType.民主,
                new List<TemporaryFactionType>
                {
                    TemporaryFactionType.开放移民, TemporaryFactionType.降低赋税, TemporaryFactionType.提高福利,
                    TemporaryFactionType.拓展金融霸权, TemporaryFactionType.推行普选, TemporaryFactionType.开放党禁
                }
            },
            {
                FactionType.革命,
                new List<TemporaryFactionType> { TemporaryFactionType.输出革命, TemporaryFactionType.扶持革命党, TemporaryFactionType.禁党 }
            },
            {
                FactionType.共产,
                new List<TemporaryFactionType>
                {
                    TemporaryFactionType.输出革命, TemporaryFactionType.扶持革命党, TemporaryFactionType.禁党,
                    TemporaryFactionType.土地改革, TemporaryFactionType.提高福利
                }
            },
            {
                FactionType.神权,
                new List<TemporaryFactionType>
                {
                    TemporaryFactionType.宗教同化, TemporaryFactionType.划地给教廷,
                    TemporaryFactionType.恢复圣地, TemporaryFactionType.确立国教, TemporaryFactionType.神授君权,
                    TemporaryFactionType.索取皇位, TemporaryFactionType.颁布金玺诏书,
                    TemporaryFactionType.争夺主教叙任权
                }
            },
            {
                FactionType.融入,
                new List<TemporaryFactionType>
                {
                    TemporaryFactionType.宗教融入, TemporaryFactionType.制度融入, TemporaryFactionType.文化转化,
                    TemporaryFactionType.分封, TemporaryFactionType.谋求统一, TemporaryFactionType.索取皇位
                }
            },
            {
                FactionType.同化,
                new List<TemporaryFactionType>
                {
                    TemporaryFactionType.宗教同化, TemporaryFactionType.游牧化, TemporaryFactionType.劫掠,
                    TemporaryFactionType.游牧扩张, TemporaryFactionType.对外扩张, TemporaryFactionType.索取皇位, TemporaryFactionType.文化同化
                }
            },
            {
                // 后党(见 CliqueSystem)
                FactionType.外戚,
                new List<TemporaryFactionType>
                {
                    TemporaryFactionType.太后临朝, TemporaryFactionType.封赏后族, TemporaryFactionType.册立储君,
                    TemporaryFactionType.转世袭, TemporaryFactionType.索取皇位
                }
            },
            {
                // 阉党
                FactionType.宦官,
                new List<TemporaryFactionType>
                {
                    TemporaryFactionType.宦官掌兵, TemporaryFactionType.恢复世袭皇权, TemporaryFactionType.颁布帝国治安令,
                    TemporaryFactionType.提高赋税, TemporaryFactionType.派矿监税使
                }
            }
        };

    public static PlayerFactionConfig Config = new PlayerFactionConfig();

    static FactionManager()
    {
        foreach (var claims in FactionConfig.Values)
            if (!claims.Contains(TemporaryFactionType.开放党禁)) claims.Add(TemporaryFactionType.开放党禁);
    }

    public static void init()
    {
        Load();
        ConvertToObjectFromFactionType();
    }
    public static void ConvertToObjectFromFactionType()
    {

        var candidateTypes = EmpireCraft.Scripts.HelperFunc.SafeTypeDiscovery.GetConcreteDerivedTypes(
                typeof(TemporaryFaction), AppDomain.CurrentDomain.GetAssemblies(),
                message => LogService.LogWarning(message))
            .ToList();

        foreach (var e in candidateTypes)
        {
            // 约定：类名为 "TempFac_" + 枚举名
            string className = e.ToString().Split('.').Last();
            var t = candidateTypes.FirstOrDefault(x => x.Name == className);
            if (t == null)
            {
                LogService.LogError($"TemporaryFaction class not found: {className}");
                continue;
            }
            try
            {
                var inst = Activator.CreateInstance(t) as TemporaryFaction;
                if (inst == null) continue;
                if (!Config.StoredTemporaryFaction.ContainsKey(inst.type))
                {
                    Config.StoredTemporaryFaction.Add(inst.type, inst);
                    LogService.LogInfo($"初始化诉求{inst.type}"); 
                }
            }
            catch (Exception ex)
            {
                LogService.LogError($"Create TemporaryFaction failed: {className}, {ex}");
            }
        }
    }

    public static bool Save()
    {
        try
        {
            string SCP = JsonConvert.SerializeObject(Config, Formatting.Indented);
            string parentFolder = Directory.GetParent(ModClass._declare.FolderPath)?.FullName;
            if (parentFolder != null)
            {
                string path = Path.Combine(parentFolder, "PlayerFactionConfig.json");

                File.WriteAllText(path, SCP);
                LogService.LogInfo("储存用户派系配置数据成功");
                return true;
            }

            return false;
        }
        catch
        {
            LogService.LogInfo("储存用户派系配置数据失败");
            return false;
        }
    }

    public static void Load()
    {
        try
        {

            string parentFolder = Directory.GetParent(ModClass._declare.FolderPath)?.FullName;
            if (parentFolder != null)
            {
                string path = Path.Combine(parentFolder, "PlayerFactionConfig.json");
                if (File.Exists(path))
                {
                    string text = File.ReadAllText(path);
                    Config = JsonConvert.DeserializeObject<PlayerFactionConfig>(text) ?? new PlayerFactionConfig();
                    // 读不出类型而跳过的诉求是空值，清掉免得后面克隆时出错
                    Config.StoredTemporaryFaction ??= new Dictionary<TemporaryFactionType, TemporaryFaction>();
                    foreach (TemporaryFactionType key in Config.StoredTemporaryFaction
                                 .Where(pair => pair.Value == null).Select(pair => pair.Key).ToList())
                        Config.StoredTemporaryFaction.Remove(key);
                    foreach (FixedFaction saved in (Config.PlayerFactions ?? new List<FixedFaction>())
                             .Concat(Config.PlayerRegimeFactions?.Values.SelectMany(list => list ?? new List<FixedFaction>()) ??
                                     Enumerable.Empty<FixedFaction>()))
                        saved?.TemporaryFactions?.RemoveAll(claim => claim == null);
                    if (Config?.PlayerRegimeFactions != null &&
                        Config.PlayerRegimeFactions.TryGetValue(RegimeType.Feudalism, out List<FixedFaction> factions))
                    {
                        foreach (FixedFaction faction in factions)
                        {
                            if (faction != null && faction.ClaimCatalogVersion < FixedFaction.CurrentClaimCatalogVersion)
                            {
                                faction.MigrateFeudalClaimCatalog();
                            }
                        }
                    }
                    return;
                }
            }
            LogService.LogInfo("无用户派系配置");
        }
        catch
        {
            LogService.LogInfo("加载用户派系配置出错");
        }
    }
}

public class PlayerFactionConfig
{
    public Dictionary<TemporaryFactionType, TemporaryFaction> StoredTemporaryFaction = new ();
    public List<FixedFaction> PlayerFactions = new List<FixedFaction>();
    public Dictionary<RegimeType, List<FixedFaction>> PlayerRegimeFactions = new Dictionary<RegimeType, List<FixedFaction>>();
}
public enum FactionType
{
    原始,
    尊王,  //王室为主
    诸侯,  //诸侯为主
    中央,  //西方王室
    自治,  //西方自治
    攘夷,  //主战
    绥靖,  //主和
    血脉, //国王为单一血脉
    僭主, //霸者为王
    神权, //宗教至上
    共和,  //反移民，发展自己
    民主,  //移民，吸血国外
    革命,  //一党，革命输出
    融入,  //融入帝国中最大的文明
    同化,  //同化掉其他地区的文明
    共产,  //社会主义
    无,
    外戚,  //后党(朋党，见 CliqueSystem)；追加在末尾
    宦官   //阉党
}
public class FixedFaction
{
    // 2：派系诉求重新分配(血脉、攘夷、绥靖、尊王、民主、融入、同化)
    // 3：加修氏族志(尊王、绥靖)、抑豪强(尊王、中央)，旧存档的派系按新清单重建一次
    // 4：劫掠也给领主(自治)、部落(原始)派；5：文化同化、文化转化开给各政体
    // 6：中央(法家变法派)也能提转天朝制度
    public const int CurrentClaimCatalogVersion = 6;
    public string _id;
    public bool only_king;
    //特质需求（拥有该特质的人会更加倾向于加入此派系）
    public List<string> _requiredTraits = new();
    public List<string> RequiredTraits = new();
    public FactionType Type { get; set; }
    public bool Ban { get; set; } = false;
    // —— 政党(开放党禁后派系改组为政党，见 PartySystem) ——
    public bool IsParty { get; set; }
    public PartyIdeology Ideology { get; set; } = PartyIdeology.Centrism;
    public string OriginFactionName { get; set; } = "";
    public long PartyFounderId { get; set; } = -1L;
    public double PartyFoundedAt { get; set; } = -1d;
    public int ZeroSeatElections { get; set; }
    // —— 党产、民调、党内与党际(用户 2026-11-10 "政党总感觉是空壳"，见 PartyFinanceSystem、PartyInnerSystem、PartyRelations)。旧档 0 / 空 / -1 ——
    public float PartyFunds { get; set; }
    // 这一回连续执政从哪年起(执政磨损，见 PartyFinanceSystem.UpdateApproval)；旧档 -1，头一回结算时补成当年
    public double GoverningSince { get; set; } = -1d;
    // 这一回执政的施政纲领记进史书的时间(见 GovernmentProgramSystem)；旧档 -1
    public double ProgramAnnouncedAt { get; set; } = -1d;
    // 纲领偏离本理念锚点的偏移(四轴：经济、权力、传统、民族，见 PartyPlatformSystem)；旧档没有，从锚点重新漂
    public float[] PlatformOffset { get; set; }
    // 旧档二维光谱上的偏移，改四轴坐标后不再用，留着只为读旧档不报错
    public float PlatformX { get; set; }
    public float PlatformY { get; set; }
    public float PartyIncome { get; set; }
    public Dictionary<string, float> PartyIncomeParts { get; set; } = new();
    public float CampaignSpend { get; set; }
    public double CampaignAt { get; set; } = -1d;
    // 民调：最近十年每年估一次的全国得票率(%)，新的在后
    public List<float> PollHistory { get; set; } = new();
    // 党代会选出的党魁与当选时间；党纪(0~100)；党内最大的一翼(理念与本党不同的党员按理念聚成的一群)及其占比
    public long ElectedLeaderId { get; set; } = -1L;
    public double LeaderElectedAt { get; set; } = -1d;
    public float Discipline { get; set; } = 50f;
    public string WingIdeology { get; set; } = "";
    public float WingShare { get; set; }
    // 上一届大选比再上一届少了几成议席(0~1)，党内追责与分裂用
    public float LastSeatLoss { get; set; }
    // 对别党的好感记忆(党 id → 加减)，与理念远近合成好感(见 PartyRelations.Relation)
    public Dictionary<string, float> PartyMemory { get; set; } = new();
    // —— 朋党(党禁前的华夏朝堂派系像政党一样兴衰，见 CliqueSystem)：理念记在 Ideology ——
    public bool IsClique { get; set; }
    public double CliqueFoundedAt { get; set; } = -1d;
    // —— 手动设定(添加派系窗口、派系详情，见 FactionEditor) ——
    // 理念是手选的：不再由阶层倾向推算(以前自定义派系没有阶层倾向，一律落在中间派)
    public bool IdeologyChosen { get; set; }
    // 起名方式：0 自定(手改的名字)，1 默认名(随理念)，2 魁首之姓(魁首换人跟着改，如"严党")
    public int NameMode { get; set; }
    public string Name { set; get; }
    public long EmpireId { get; set; } = -1L;
    // 制度倾向：神力固定的倾向推行节点、想回退的节点(空 = 按支持/反对权重自动挑)(用户 2026-11-11 "派系可以有自己倾向的文化制度节点""或者回退，但是回退阻力应当巨大"，见 InstitutionSystem.FactionAgenda)
    public string PreferredInstitution { get; set; } = "";
    public string RevertInstitution { get; set; } = "";
    // 科技革新：神力固定的倾向科技(空 = 按立场自动挑)(用户 2026-11-11 "还有派系会支持的科技革新""也可以并行"，见 TechDriveSystem)
    public string PreferredTech { get; set; } = "";
    public bool Hide { get; set; } = false;
    public bool Force = false; 
    [JsonIgnore]
    public AdvancedButton LockButton { get; set; }
    [JsonIgnore] 
    public AutoVertLayoutGroup CardUI;
    [JsonIgnore] 
    public Empire Empire => ModClass.EMPIRE_MANAGER.get(EmpireId);
    public List<long> Members = new();
    // 抽象阶层政治基础：亲和度(-100~100)是派系的长期定位；好感与支持份额(0~100)
    // 会被诉求、制度和年度竞争改变。它们不代表具体人物入党。
    public Dictionary<SocialClass, float> ClassAffinities = new();
    public Dictionary<SocialClass, float> ClassFavor = new();
    public Dictionary<SocialClass, float> ClassSupport = new();
    public Dictionary<SocialClass, string> ClassFavorSources = new();
    [JsonIgnore] public float ClassPower;
    // 成员与首领记人物编号(有实体的 = 单位编号，凭空入谱的 = 族谱身份 actor_id，见 FactionPeople)。
    // 纯净地图下成员可以没有实体(2026-12-01 第 7 期)：AllMembers 仍只给地图上的实体；按人读用 MemberViews
    [JsonIgnore] public List<Actor> AllMembers => Members.Select(id => World.world.units.get(id))
        .Where(actor => actor != null && !actor.isRekt()).ToList();
    // 在世的成员(人物视图)：有小人的模式同 AllMembers；纯净地图下连没有实体的成员(族谱里在世的虚拟族人)一起
    [JsonIgnore]
    public List<PersonView> MemberViews
    {
        get
        {
            if (!PureMapMode.Enabled) return AllMembers.Select(PersonView.Of).Where(member => member.Exists).ToList();
            var result = new List<PersonView>();
            var seen = new HashSet<long>();
            foreach (long id in Members ?? new List<long>())
            {
                PersonView member = FactionPeople.Of(id);
                if (!member.Exists || !FactionPeople.Living(member) || !seen.Add(member.Id)) continue;
                result.Add(member);
            }
            return result;
        }
    }
    [JsonIgnore]
    public int Count => Members.Count;
    [JsonIgnore]
    public int CentralRatio => Empire?.CoreKingdom?.GetFactionRatioValue(this) ?? 0;
    [JsonIgnore]
    public int TotalPower => CentralRatio;
    //倾向于推动的政策
    [JsonIgnore]
    public List<TemporaryFactionType> TemporaryFactionTypes => FactionManager.FactionConfig.TryGetValue(Type, out var tfList)? tfList : null;
    public List<TemporaryFactionType> TemporaryFactionTypesRecord;
    public List<TemporaryFaction> TemporaryFactions;
    public int ClaimCatalogVersion;
    public long Leader = -1L;
    [JsonIgnore]
    public float LastJoinProb { get; private set; } // 记录最近一次计算结果(0~1)

    public bool IsAnyTFactionRuns()
    {
        return TemporaryFactions.Any(tf => tf?.IsStarted() ?? false);
    }

    public void RecoverTrait()
    {
        RequiredTraits = _requiredTraits.ToList();
    }
    public TemporaryFaction GetAnyTFactionRuns()
    {
        return TemporaryFactions.Find(tf => tf?.IsStarted() ?? false);
    }
    // 诉求清单：政党用本理念的诉求(已存在 Record 里)；派系按类型取配置，类型没配诉求(如共产)时给空表而不是 null
    private List<TemporaryFactionType> GetClaimCatalog() =>
        IsParty && TemporaryFactionTypesRecord != null
            ? TemporaryFactionTypesRecord
            : TemporaryFactionTypes ?? TemporaryFactionTypesRecord ?? new List<TemporaryFactionType>();

    // 存档用的副本：保留 id、名称、党员、领袖、理念、阶层基础等全部持久字段；
    // 诉求对象(抽象类，无法反序列化)不存，读档后按诉求清单重新生成(FixMissedTemporaryFactions)
    public FixedFaction ToSaveCopy()
    {
        var copy = (FixedFaction)MemberwiseClone();
        copy.Members = new List<long>(Members ?? new List<long>());
        copy.TemporaryFactions = null;
        copy.LockButton = null;
        copy.CardUI = null;
        return copy;
    }

    public FixedFaction Clone()
    {
        FixedFaction newFaction = new FixedFaction()
        {
            _id = Guid.NewGuid().ToString(),
            RequiredTraits = _requiredTraits.ToList(),
            _requiredTraits = _requiredTraits,
            only_king = only_king,
            Type = Type,
            Ban = Ban,
            Name = Name,
            EmpireId = EmpireId,
            Members = new (),
            ClassAffinities = new Dictionary<SocialClass, float>(ClassAffinities ?? new()),
            ClassFavor = new Dictionary<SocialClass, float>(ClassFavor ?? new()),
            ClassSupport = new Dictionary<SocialClass, float>(ClassSupport ?? new()),
            ClassFavorSources = new Dictionary<SocialClass, string>(ClassFavorSources ?? new()),
            Leader = -1L,
            TemporaryFactionTypesRecord = new List<TemporaryFactionType>(GetClaimCatalog()),
            ClaimCatalogVersion = CurrentClaimCatalogVersion,
            IsParty = IsParty,
            Ideology = Ideology,
            OriginFactionName = OriginFactionName,
            PartyFounderId = PartyFounderId,
            PartyFoundedAt = PartyFoundedAt,
            IsClique = IsClique,
            CliqueFoundedAt = CliqueFoundedAt,
            PreferredInstitution = PreferredInstitution,
            RevertInstitution = RevertInstitution,
            PreferredTech = PreferredTech,
            IdeologyChosen = IdeologyChosen,
            NameMode = NameMode
        };
        TemporaryFactionTypesRecord = new List<TemporaryFactionType>(GetClaimCatalog());
        newFaction.TemporaryFactions = newFaction.ConvertToObjectFromFactionType();
        newFaction.TemporaryFactions.ForEach(tf=>tf.Init(newFaction));
        return newFaction;
    }
    public FixedFaction DeepClone()
    {
        FixedFaction newFaction = new FixedFaction()
        {
            _id = Guid.NewGuid().ToString(),
            RequiredTraits = RequiredTraits,
            _requiredTraits = _requiredTraits,
            only_king = only_king,
            Type = Type,
            Ban = Ban,
            Name = Name,
            EmpireId = EmpireId,
            Members = new (),
            ClassAffinities = new Dictionary<SocialClass, float>(ClassAffinities ?? new()),
            ClassFavor = new Dictionary<SocialClass, float>(ClassFavor ?? new()),
            ClassSupport = new Dictionary<SocialClass, float>(ClassSupport ?? new()),
            ClassFavorSources = new Dictionary<SocialClass, string>(ClassFavorSources ?? new()),
            Leader = -1L,
            TemporaryFactions = TemporaryFactions,
            TemporaryFactionTypesRecord = TemporaryFactionTypesRecord,
            ClaimCatalogVersion = ClaimCatalogVersion,
            IsParty = IsParty,
            Ideology = Ideology,
            OriginFactionName = OriginFactionName,
            PartyFounderId = PartyFounderId,
            PartyFoundedAt = PartyFoundedAt,
            IsClique = IsClique,
            CliqueFoundedAt = CliqueFoundedAt,
            PreferredInstitution = PreferredInstitution,
            RevertInstitution = RevertInstitution,
            PreferredTech = PreferredTech,
            IdeologyChosen = IdeologyChosen,
            NameMode = NameMode
        };
        newFaction.TemporaryFactions = newFaction.ConvertToObjectFromFactionType();
        newFaction.TemporaryFactions.ForEach(tf=>tf.Init(newFaction));
        return newFaction;
    }

    public void FixMissedTemporaryFactions()
    {
        // 古代学说按所在文化线来：旧档里记着本文化线没有的(西方派系选了宦官……)就近换成本线有的，见 CultureDoctrines
        GeneralSystems.CultureDoctrines.Normalize(this);
        bool catalogChanged = false;
        // Eligibility follows population pressure and institutional prerequisites.
        TemporaryFactionTypesRecord ??= new List<TemporaryFactionType>();
        if (!TemporaryFactionTypesRecord.Contains(TemporaryFactionType.开放党禁))
        {
            TemporaryFactionTypesRecord.Add(TemporaryFactionType.开放党禁);
            catalogChanged = true;
        }
        // 公共议题(赋税、战和、取士；朋党朝廷还有谋求统一)：每个派系都能上奏，见 CourtIssues
        if (!IsParty)
            foreach (TemporaryFactionType issue in GeneralSystems.CourtIssues.PublicIssuesFor(this))
            {
                if (TemporaryFactionTypesRecord.Contains(issue)) continue;
                TemporaryFactionTypesRecord.Add(issue);
                catalogChanged = true;
            }
        // 政党按理念补上后来加进纲领的诉求(用户 2026-11-11 新增议题，见 PartySystem.IdeologyClaims)；手改理念的照新理念
        if (IsParty)
            foreach (TemporaryFactionType issue in GeneralSystems.PartySystem.ClaimsOf(Ideology) ?? new List<TemporaryFactionType>())
            {
                if (TemporaryFactionTypesRecord.Contains(issue)) continue;
                TemporaryFactionTypesRecord.Add(issue);
                catalogChanged = true;
            }
        if (ClaimCatalogVersion < CurrentClaimCatalogVersion && Empire?.CoreKingdom != null)
        {
            if (ClaimCatalogVersion < 2 && !IsParty) catalogChanged |= MigrateClaimCatalogV2();
            if (ClaimCatalogVersion < 3 && !IsParty) catalogChanged |= MigrateClaimCatalogV3();
            if (ClaimCatalogVersion < 4 && !IsParty) catalogChanged |= MigrateClaimCatalogV4();
            if (ClaimCatalogVersion < 5 && !IsParty) catalogChanged |= MigrateClaimCatalogV5();
            if (ClaimCatalogVersion < 6 && !IsParty) catalogChanged |= MigrateClaimCatalogV6();
            if (Empire.CoreKingdom.GetRegime()?.type == RegimeType.Feudalism)
                catalogChanged |= MigrateFeudalClaimCatalog();
            ClaimCatalogVersion = CurrentClaimCatalogVersion;
        }
        if (catalogChanged || TemporaryFactions == null || TemporaryFactions.Count == 0 || TemporaryFactions.Any(tf => tf == null))
        {
            TemporaryFactions = ConvertToObjectFromFactionType();
            foreach (var tf in TemporaryFactions)
            {
                tf?.Init(this);   // ← 始终把 EmpireId 等运行时信息灌进去
            }
        }
        foreach (var tf in TemporaryFactions)
        {
            if (IsParty && tf != null) tf.ShowAsPlot = false;
            if (Empire != null)
            {
                tf.SetEmpire(Empire); // ← 始终把 EmpireId 等运行时信息灌进去
            }
        }
    }

    // 版本 2：诉求重新分配后，旧存档里的派系照新清单增删(只动这次调整过的诉求，制度解锁等别处加的不动)
    private bool MigrateClaimCatalogV2()
    {
        TemporaryFactionTypesRecord ??= new List<TemporaryFactionType>();
        (TemporaryFactionType[] remove, TemporaryFactionType[] add) = Type switch
        {
            FactionType.血脉 => (new[] { TemporaryFactionType.宗教同化 }, new[] { TemporaryFactionType.神授君权 }),
            FactionType.攘夷 => (new[] { TemporaryFactionType.转周制 }, Array.Empty<TemporaryFactionType>()),
            FactionType.绥靖 => (Array.Empty<TemporaryFactionType>(),
                new[] { TemporaryFactionType.推行三省六部, TemporaryFactionType.设立内阁 }),
            FactionType.尊王 => (Array.Empty<TemporaryFactionType>(), new[] { TemporaryFactionType.复辟帝制 }),
            FactionType.民主 => (Array.Empty<TemporaryFactionType>(), new[] { TemporaryFactionType.推行普选 }),
            FactionType.融入 => (new[] { TemporaryFactionType.劫掠, TemporaryFactionType.游牧扩张 },
                Array.Empty<TemporaryFactionType>()),
            FactionType.同化 => (new[] { TemporaryFactionType.分封, TemporaryFactionType.谋求统一 },
                new[] { TemporaryFactionType.游牧扩张 }),
            _ => (Array.Empty<TemporaryFactionType>(), Array.Empty<TemporaryFactionType>())
        };
        bool changed = false;
        foreach (TemporaryFactionType claim in remove)
        {
            if (TemporaryFactions?.Any(tf => tf != null && tf.type == claim && tf.IsStarted()) == true) continue;
            changed |= TemporaryFactionTypesRecord.Remove(claim);
        }
        foreach (TemporaryFactionType claim in add)
        {
            if (TemporaryFactionTypesRecord.Contains(claim)) continue;
            TemporaryFactionTypesRecord.Add(claim);
            changed = true;
        }
        return changed;
    }

    // 版本 3：世家(见 GentrySystem)——尊王加修氏族志、抑豪强，绥靖加修氏族志，中央加抑豪强
    private bool MigrateClaimCatalogV3()
    {
        TemporaryFactionTypesRecord ??= new List<TemporaryFactionType>();
        TemporaryFactionType[] add = Type switch
        {
            FactionType.尊王 => new[] { TemporaryFactionType.修氏族志, TemporaryFactionType.抑豪强 },
            FactionType.绥靖 => new[] { TemporaryFactionType.修氏族志 },
            FactionType.中央 => new[] { TemporaryFactionType.抑豪强 },
            _ => Array.Empty<TemporaryFactionType>()
        };
        bool changed = false;
        foreach (TemporaryFactionType claim in add)
        {
            if (TemporaryFactionTypesRecord.Contains(claim)) continue;
            TemporaryFactionTypesRecord.Add(claim);
            changed = true;
        }
        return changed;
    }

    // 版本 4：劫掠按文化特性(用户 2026-10-19 选"加文化特性与节点过滤")——领主(自治)、部落(原始)也能提，有劫掠传统的文化才提得出
    private bool MigrateClaimCatalogV4()
    {
        TemporaryFactionTypesRecord ??= new List<TemporaryFactionType>();
        if (Type is not (FactionType.自治 or FactionType.原始) ||
            TemporaryFactionTypesRecord.Contains(TemporaryFactionType.劫掠)) return false;
        TemporaryFactionTypesRecord.Add(TemporaryFactionType.劫掠);
        return true;
    }

    // 版本 5：文化同化、文化转化开给各政体(用户 2026-10-19 选"可和平同化、留少数族群"；以前同化只有攘夷派、
    // 转化只有融入派——封建、阿拉伯、周制、幕府、城邦帝国都同化不了、也改不了法理文化)
    private bool MigrateClaimCatalogV5()
    {
        TemporaryFactionTypesRecord ??= new List<TemporaryFactionType>();
        TemporaryFactionType? claim = Type switch
        {
            FactionType.中央 or FactionType.僭主 or FactionType.尊王 or FactionType.同化 => TemporaryFactionType.文化同化,
            FactionType.自治 or FactionType.血脉 or FactionType.绥靖 or FactionType.诸侯 or FactionType.共和 =>
                TemporaryFactionType.文化转化,
            _ => null
        };
        if (claim == null || TemporaryFactionTypesRecord.Contains(claim.Value)) return false;
        TemporaryFactionTypesRecord.Add(claim.Value);
        return true;
    }

    // 版本 6：中央(法家变法派)也能提转天朝制度。诉求对象按 TemporaryFactionTypesRecord 生成，只改配置、升版本号
    // 而不迁移的话，旧存档里的中央派系(含已立的变法派朋党)清单上没有这一条，永远提不出来
    private bool MigrateClaimCatalogV6()
    {
        TemporaryFactionTypesRecord ??= new List<TemporaryFactionType>();
        if (Type != FactionType.中央 || TemporaryFactionTypesRecord.Contains(TemporaryFactionType.转天朝制度)) return false;
        TemporaryFactionTypesRecord.Add(TemporaryFactionType.转天朝制度);
        return true;
    }

    public bool MigrateFeudalClaimCatalog()
    {
        TemporaryFactionTypesRecord ??= new List<TemporaryFactionType>();
        IEnumerable<TemporaryFactionType> additions = Type switch
        {
            FactionType.中央 => new[]
            {
                TemporaryFactionType.恢复世袭皇权,
                TemporaryFactionType.颁布帝国治安令,
                TemporaryFactionType.争夺主教叙任权
            },
            FactionType.自治 => new[]
            {
                TemporaryFactionType.颁布金玺诏书,
                TemporaryFactionType.确认诸侯特权
            },
            FactionType.神权 => new[]
            {
                TemporaryFactionType.颁布金玺诏书,
                TemporaryFactionType.争夺主教叙任权
            },
            _ => Array.Empty<TemporaryFactionType>()
        };

        bool changed = false;
        foreach (TemporaryFactionType addition in additions)
        {
            if (TemporaryFactionTypesRecord.Contains(addition)) continue;
            TemporaryFactionTypesRecord.Add(addition);
            changed = true;
        }
        ClaimCatalogVersion = CurrentClaimCatalogVersion;
        return changed;
    }
    /// <summary>
    /// 将诉求类别转化为实例
    /// </summary>
    /// <returns></returns>
    public List<TemporaryFaction> ConvertToObjectFromFactionType()
    {
        var result = new List<TemporaryFaction>();
        var typesToBuild = TemporaryFactionTypesRecord; // 你的属性：List<TemporaryFactionType>
        if (typesToBuild == null || typesToBuild.Count == 0)
            return result;

        foreach (var e in typesToBuild)
        {
            if (FactionManager.Config.StoredTemporaryFaction.TryGetValue(e, out var value))
            {
                var tf = TemporaryFactions?.Find(tf => tf.type == e);
                var new_tf = value.Clone(this);
                if (tf != null)
                {
                    new_tf.CopyRuntimeStateFrom(tf);
                }
                result.Add(new_tf);
            }
        }
        return result;
    }
    public float CalcPossibility(Actor pActor, float minProb = 0.5f, float maxProb = 0.95f)
    {
        int required = RequiredTraits?.Count ?? 0;
        if (required <= 0) { LastJoinProb = minProb; return LastJoinProb; }

        int matched = 0;
        if (RequiredTraits != null)
            foreach (var trait in RequiredTraits)
                if (pActor.hasTrait(trait))
                    matched++;

        // 匹配占比 0~1
        float ratio = (float) matched / required;

        // 线性插值：匹配越多，越接近 maxProb
        float prob = minProb + (maxProb - minProb) * ratio;

        // 存一下并返回
        LastJoinProb = prob;
        if (only_king && !pActor.IsRulerPerson())
        {
            return 0;
        }
        return prob;
    }

    // 同上，按人物视图(没有实体的按人物表记的特质)
    public float CalcPossibility(PersonView person, float minProb = 0.5f, float maxProb = 0.95f)
    {
        if (person.Body != null) return CalcPossibility(person.Body, minProb, maxProb);
        int required = RequiredTraits?.Count ?? 0;
        if (required <= 0) { LastJoinProb = minProb; return LastJoinProb; }
        int matched = RequiredTraits.Count(person.HasTrait);
        LastJoinProb = minProb + (maxProb - minProb) * matched / required;
        return only_king && !person.IsKing ? 0 : LastJoinProb;
    }

    public void AddMember(Actor pActor)
    {
        if (pActor == null || pActor.isRekt() || pActor.IsWarMachine()) return;
        pActor.GetOrCreate().factionID = GetID();
        if (!Members.Contains(pActor.id)) Members.Add(pActor.id);
        if (!HasLeader)
        {
            SetLeader(pActor);
        }
    }

    // 按人物视图入派(没有实体的人：派系编号记进扩展数据)
    public void AddMember(PersonView person)
    {
        if (person.Body != null)
        {
            AddMember(person.Body);
            return;
        }
        if (!FactionPeople.Living(person) || person.Id <= 0) return;
        Enlist(person);
        // 没有首领就由他领头：直接记首领，不再经 SetLeader → FactionPeople.Join → AddMember 绕一圈
        // (派系还没挂进朝廷时 FactionOf 认不出本派，会来回调用到栈溢出)
        if (!HasLeader && IsEligibleLeader(person)) BecomeLeader(person);
    }

    // 记入名单、扩展数据记本派(没有实体的人)
    private void Enlist(PersonView person)
    {
        FactionPeople.Extras(person, create: true).factionID = GetID();
        Members ??= new List<long>();
        if (!Members.Contains(person.Id)) Members.Add(person.Id);
    }

    // 立为首领(没有实体的人)：记首领、按魁首之姓改名、记日志与生平
    private void BecomeLeader(PersonView person)
    {
        long id = person.Id;
        Leader = id;
        Members ??= new List<long>();
        if (!Members.Contains(id)) Members.Add(id);
        FactionEditor.FollowLeaderName(this);
        TranslateHelper.LogOfficerBecomeFactionLeader(person.Name, this);
        person.Note(string.Format(LM.Get("personal_history_became_faction_leader"), Name));
    }

    // 同一个人换了人物编号(虚拟族人落成新实体、为某事落成的又并回人口)：名单、首领、党代会党魁、建党人跟到新编号；
    // 编号没变也补：扩展数据补记本派(落成、并回时扩展数据只接官身，派系编号没带过去)。不在名单里的人不管
    public void Remap(long oldId, PersonView person)
    {
        long now = person.Id;
        if (now <= 0 || Members == null) return;
        if (oldId > 0 && oldId != now)
        {
            int index = Members.IndexOf(oldId);
            if (index >= 0)
            {
                if (Members.Contains(now)) Members.RemoveAt(index);
                else Members[index] = now;
            }
            if (Leader == oldId) Leader = now;
            if (ElectedLeaderId == oldId) ElectedLeaderId = now;
            if (PartyFounderId == oldId) PartyFounderId = now;
        }
        if (!Members.Contains(now)) return;
        ActorExtension.ActorExtraData data = FactionPeople.Extras(person, create: true);
        if (data != null && string.IsNullOrEmpty(data.factionID)) data.factionID = GetID();
    }

    public void Update()
    {
        if (Ban || Empire == null || Empire.isRekt() || Empire.IsArchived()) return;
        FactionClassSystem.EnsureProfile(this);
        Members ??= new List<long>();
        if (PureMapMode.Enabled)
        {
            UpdatePeople();
            return;
        }
        Members.RemoveAll(id =>
        {
            Actor member = World.world.units.get(id);
            return member == null || member.isRekt() || !member.isAlive() || member.kingdom?.GetEmpire() != Empire ||
                   member.GetFaction() != this;
        });

        Actor currentLeader = GetLeader();
        if (currentLeader != null)
        {
            // 党代会选出的党魁任内不因官职高低被换掉，等下届党代会(见 PartyInnerSystem)
            if (IsParty && ElectedLeaderId == currentLeader.id) return;
            if (!OfficeSelector.IsPreferredOfficeCandidate(currentLeader, Empire.CoreKingdom))
            {
                Actor preferredMember = Members.Select(id => World.world.units.get(id))
                    .Where(actor => IsEligibleLeader(actor) && actor.IsOnOffice() && actor.HasOfficeIdentity() &&
                                    OfficeSelector.IsPreferredOfficeCandidate(actor, Empire.CoreKingdom))
                    .OrderByDescending(actor => actor.data?.renown ?? 0)
                    .ThenByDescending(actor => actor.GetIdentity()?.TotalPerformance ?? 0d)
                    .FirstOrDefault();
                if (preferredMember != null) SetLeader(preferredMember);
            }
            return;
        }
        Actor candidate = Members.Select(id => World.world.units.get(id))
            .Where(IsEligibleLeader)
            .OrderByDescending(actor => OfficeSelector.IsPreferredOfficeCandidate(actor, Empire.CoreKingdom))
            .ThenByDescending(actor => actor.data?.renown ?? 0)
            .ThenByDescending(actor => actor.GetIdentity()?.TotalPerformance ?? 0d)
            .FirstOrDefault();
        candidate ??= Empire.getUnits().Where(actor => IsEligibleLeader(actor) && !actor.HasFaction() &&
                actor.IsOnOffice() && actor.HasOfficeIdentity())
            .OrderByDescending(actor => OfficeSelector.IsPreferredOfficeCandidate(actor, Empire.CoreKingdom))
            .ThenByDescending(actor => actor.data?.renown ?? 0).FirstOrDefault();
        candidate ??= Empire.getUnits().Where(actor => IsEligibleLeader(actor) && !actor.HasFaction())
            .OrderByDescending(actor => OfficeSelector.IsPreferredOfficeCandidate(actor, Empire.CoreKingdom))
            .ThenByDescending(actor => actor.data?.renown ?? 0).FirstOrDefault();
        if (candidate == null) return;
        if (candidate.GetFaction() != this) candidate.SetFaction(this);
        else SetLeader(candidate);
        FactionEditor.FollowLeaderName(this);
    }

    // 纯净地图的年度整理(2026-12-01 第 7 期)：成员可以没有实体——只剔死人、真正失效的人(族谱说在世、实体却没了)、
    // 出了本帝国的、扩展数据里已不记本派的；虚拟族人落成换了新编号的跟到新编号。首领按人物视图挑：
    // 在任、有官身、合乎任官讲究的成员优先，其次本朝还没入派的任上者(官职表里没有实体的也算)，再次地图上的人
    private void UpdatePeople()
    {
        for (int i = 0; i < Members.Count; i++)
        {
            long id = Members[i];
            PersonView member = FactionPeople.Of(id);
            // 落成换了编号(落成时扩展数据只接官身，派系编号没带过去)：改记新编号、补上派系编号
            if (member.Body == null && member.Identity != null && KinRoster.OnMap(member.Identity))
                member = PersonView.Of(member.Identity._actor);
            if (member.Body == null || member.Body.data.id == id) continue;
            Remap(id, member);
            // Remap 可能因新编号已在名单里而删掉一格：这一格重看
            if (i < Members.Count && Members[i] != member.Body.data.id) i--;
        }
        var seen = new HashSet<long>();
        var dropped = new List<long>();
        Members.RemoveAll(id =>
        {
            if (!seen.Add(id)) return true;
            PersonView member = FactionPeople.Of(id);
            bool drop = !member.Exists || member.Id != id || !FactionPeople.Living(member) ||
                        member.Body != null && (member.Body.isRekt() || !member.Body.isAlive()) ||
                        FactionPeople.EmpireOf(member) != Empire || FactionPeople.FactionOf(member) != this;
            if (drop) dropped.Add(id);
            return drop;
        });
        // 剔出名单的人扩展数据还记着本派的清掉(出了本帝国的、名单与扩展数据对不上的)：不然 FactionOf 跨帝国找回本派，
        // 这人以后哪一派都入不了
        foreach (long id in dropped) ForgetMember(id);
        if (Leader > 0 && !Members.Contains(Leader)) Leader = -1L;

        Kingdom core = Empire.CoreKingdom;
        PersonView current = GetLeaderPerson();
        if (current.Exists)
        {
            // 党代会选出的党魁任内不因官职高低被换掉，等下届党代会(见 PartyInnerSystem)
            if (IsParty && ElectedLeaderId == current.Id) return;
            if (!FactionPeople.Preferred(current, core))
            {
                PersonView preferred = MemberViews
                    .Where(person => IsEligibleLeader(person) && person.IsOnOffice() &&
                                     person.GetIdentity() != null && FactionPeople.Preferred(person, core))
                    .OrderByDescending(person => person.Renown)
                    .ThenByDescending(FactionPeople.Performance)
                    .FirstOrDefault();
                if (preferred.Exists) SetLeader(preferred);
            }
            return;
        }
        PersonView candidate = MemberViews.Where(IsEligibleLeader)
            .OrderByDescending(person => FactionPeople.Preferred(person, core))
            .ThenByDescending(person => person.Renown)
            .ThenByDescending(FactionPeople.Performance)
            .FirstOrDefault();
        if (!candidate.Exists)
            candidate = FactionPeople.OfficeHolders(Empire)
                .Where(person => IsEligibleLeader(person) && FactionPeople.FactionOf(person) == null &&
                                 person.GetIdentity() != null &&
                                 (person.Body == null || !person.Body.HasFaction()))
                .OrderByDescending(person => FactionPeople.Preferred(person, core))
                .ThenByDescending(person => person.Renown).FirstOrDefault();
        if (!candidate.Exists)
        {
            Actor actor = Empire.getUnits().Where(unit => IsEligibleLeader(unit) && !unit.HasFaction())
                .OrderByDescending(unit => OfficeSelector.IsPreferredOfficeCandidate(unit, core))
                .ThenByDescending(unit => unit.data?.renown ?? 0).FirstOrDefault();
            if (actor != null) candidate = PersonView.Of(actor);
        }
        if (!candidate.Exists) return;
        if (FactionPeople.FactionOf(candidate) != this) FactionPeople.Join(candidate, this);
        else SetLeader(candidate);
        FactionEditor.FollowLeaderName(this);
    }

    private bool IsEligibleLeader(Actor actor)
    {
        // 阉党只由宦官领头(以前缺首领时随手拉一位在任官员顶上，明君见阉党"有人领头"就诛，几乎年年诛一回)
        if (EmpireCraft.Scripts.GeneralSystems.CliqueSystem.EunuchOnly(this) && !EmpireCraft.Scripts.GeneralSystems.CliqueSystem.IsEunuch(actor))
            return false;
        return actor != null && !actor.isRekt() && actor.isAlive() && actor.isAdult() &&
               !actor.IsWarMachine() && actor != Empire?.Emperor &&
               !(KingdomRulers.Active && actor.IsEmperorPerson() && actor.kingdom == Empire?.CoreKingdom) &&
               actor.kingdom?.GetEmpire() == Empire;
    }

    // 同上，按人物视图：没有实体的要是族谱里在世的虚拟族人、成年、算本帝国的人(在任官员看官职所属)
    private bool IsEligibleLeader(PersonView person)
    {
        if (person.Body != null) return IsEligibleLeader(person.Body);
        if (EmpireCraft.Scripts.GeneralSystems.CliqueSystem.EunuchOnly(this) && !EmpireCraft.Scripts.GeneralSystems.CliqueSystem.IsEunuch(person))
            return false;
        return KinRoster.Virtual(person.Identity) && person.Adult && person.Id > 0 &&
               person.Id != (Empire == null ? -1L : Empire.EmperorPerson.Id) && FactionPeople.EmpireOf(person) == Empire;
    }

    // 首领的实体(没有实体的首领为空)：要他本人做事(原版谋划、花钱、处死)的地方用；读名字、判有没有首领用 GetLeaderPerson / HasLeader
    public Actor GetLeader()
    {
        Actor leader = World.world.units.get(Leader);
        if (!IsEligibleLeader(leader) || Members?.Contains(Leader) != true || leader.GetFaction() != this)
        {
            return null;
        }
        return leader;
    }

    // 首领(人物视图)：纯净地图下首领可以没有实体；有小人的模式同 GetLeader
    public PersonView GetLeaderPerson()
    {
        if (!PureMapMode.Enabled)
        {
            Actor body = GetLeader();
            return body != null ? PersonView.Of(body) : default;
        }
        if (Leader <= 0 || Members?.Contains(Leader) != true) return default;
        PersonView leader = FactionPeople.Of(Leader);
        if (!leader.Exists || leader.Id != Leader || !IsEligibleLeader(leader) || FactionPeople.FactionOf(leader) != this)
            return default;
        return leader;
    }

    // 有没有首领(没有实体的首领也算)：蛰伏、能否上奏这些判断用它，别用 GetLeader() == null
    [JsonIgnore]
    public bool HasLeader => PureMapMode.Enabled ? GetLeaderPerson().Exists : GetLeader() != null;

    public bool IsMember(long personId) => personId > 0 && Members?.Contains(personId) == true;

    public void BanFaction()
    {
        Ban = true;
        if (Members.Count > 0)
        {
            Members.ForEach(ClearMemberFaction);
        }
        Members.Clear();
        Leader = -1L;
    }

    // 扩展数据还记着本派的才清(有没有实体都按人物编号取，同一份)：年度整理剔掉的人用
    private void ForgetMember(long id)
    {
        ActorExtension.ActorExtraData data = PersonExtras.Get(id);
        if (data != null && data.factionID == GetID()) data.factionID = "";
    }

    // 清掉一名成员身上记的派系：有实体的照 RemoveFaction；没有实体的扩展数据还记着本派才清(派系解散、党锢、并派用)
    public void ClearMemberFaction(long id)
    {
        Actor actor = World.world.units.get(id);
        if (actor != null)
        {
            actor.RemoveFaction();
            return;
        }
        ActorExtension.ActorExtraData data = PersonExtras.Get(id);
        if (data != null && data.factionID == GetID()) data.factionID = "";
    }

    public void RemoveMember(Actor pActor)
    {
        Members.Remove(pActor.id);
        if (pActor.id == Leader)
        {
            Leader = -1L;
        }

        if (Members.Count == 0)
        {
            Leader = -1L;
        }
    }

    // 按人物编号出派(只改名单；扩展数据由调用处清，同 RemoveMember(Actor))
    public void RemoveMember(long personId)
    {
        Members?.Remove(personId);
        if (personId == Leader || Members == null || Members.Count == 0) Leader = -1L;
    }

    public void SetLeader(Actor pActor=null, long id=-1L)
    {
        long newLeaderId = pActor?.id ?? id;
        Actor newLeader = pActor ?? World.world.units.get(newLeaderId);
        if (newLeaderId <= 0 || !IsEligibleLeader(newLeader)) return;
        if (newLeader.GetFaction() != this)
        {
            newLeader.SetFaction(this);
            if (Leader == newLeaderId) return;
        }
        if (Leader == newLeaderId) return;
        Leader = newLeaderId;
        if (!Members.Contains(newLeaderId))
        {
            Members.Add(newLeaderId);
        }
        // 按魁首之姓起名的派系换了魁首跟着改名(见 FactionEditor)
        FactionEditor.FollowLeaderName(this);

        Actor leader = GetLeader();
        if (leader != null)
        {
            TranslateHelper.LogOfficerBecomeFactionLeader(leader,this);
            leader.RecordPersonalHistory(string.Format(LM.Get("personal_history_became_faction_leader"), Name));
        }
    }

    // 按人物视图立首领(没有实体的人：入派记扩展数据，生平记进族谱)
    public void SetLeader(PersonView person)
    {
        if (person.Body != null)
        {
            SetLeader(person.Body);
            return;
        }
        long id = person.Id;
        if (id <= 0 || !IsEligibleLeader(person)) return;
        // 先入本派(同 FactionPeople.Join：出旧派、记一笔生平)；不调 Join，免得 Join → AddMember → SetLeader 绕圈
        FixedFaction last = FactionPeople.FactionOf(person);
        if (last != this)
        {
            if (last != null) last.RemoveMember(id);
            if (!IsMember(id)) person.Note(string.Format(LM.Get("personal_history_joined_faction"), Name));
            Enlist(person);
        }
        if (Leader == id) return;
        BecomeLeader(person);
    }

    public void RemoveLeader()
    {
        Leader = -1L;
    }

    public string GetID()
    {
        return _id;
    }
}
