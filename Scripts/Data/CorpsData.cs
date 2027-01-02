using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 军团(借鉴钢铁雄心的师)：兵力只是数字，地图上最多一名统领实体代表(见 CorpsSystem、FrontSystem)。
// 存在所属王国的 KingdomExtraData.corps 里，随存档保存
public sealed class CorpsData
{
    public long id = -1L;
    // 本国第几军(番号)
    public int serial;
    public long kingdom_id = -1L;
    // 驻扎的军镇(征兵、补员、退伍回的城)
    public long home_city_id = -1L;
    // 军镇类别：CityPopulationSystem.ArmyPost
    public int post;
    // 现有兵力 / 满编兵力(人)
    public float strength;
    public float full;
    // 折合旧制多少个军团(原版计兵数、战争 AI 用)
    public int legions;
    // 组织度 0~100：交战下降、休整恢复，归零溃退
    public float org = 100f;
    // 任务：reserve 预备 / march 开赴 / attack 进攻 / defend 防守 / retreat 溃退休整
    public string task = "reserve";
    // 进攻或防守的那座城(战线段)
    public long sector_city_id = -1L;
    // 所在地块(地图兵牌位置)与要开往的地块
    public int zone_id = -1;
    public int target_zone_id = -1;
    // 堑壕：在同一段防守越久越高(0~0.3)
    public float entrench;
    // 统领实体(开关打开时才有)
    public long general_id = -1L;
    // 挂名的统领(关了「军团统领实体」时，纯净地图强制关)：族谱身份(PersonalClanIdentity.id)，按人认、不生成实体；-1 = 没有。
    // 旧档只有 general_id，照读(见 CorpsSystem.GeneralView)
    public long general_identity_id = -1L;
    // 手工任命的统领(族谱身份)：在任时不被调名将顶掉(见 CorpsSystem.Deploy)；-1 = 没有
    public long chosen_general = -1L;
    public bool ShouldSerializechosen_general() => chosen_general > 0;
    public double raised_at = -1d;
    // 手动组建的军(军事页"组建新军"，见 CorpsSystem.RaiseManual)：不按军制兵额自动增减、裁撤，照常补员，可手动解散
    public bool manual;
    // 军事页手改的番号(空 = 照建制、序号拼，见 CorpsSystem.Name)
    public string custom_name;
    // 直接改过兵数、凭空增派的(见 CorpsSystem.Free)：满编定死，不随兵额与人口增减；held_legions 是改之前占着的军镇兵额
    public bool fixed_size;
    public int held_legions;
    // 战力增益(成数，0.5 = 战力加五成)
    public float might;
    public bool ShouldSerializefixed_size() => fixed_size;
    public bool ShouldSerializeheld_legions() => held_legions != 0;
    public bool ShouldSerializemight() => might != 0f;
    public bool ShouldSerializecustom_name() => !string.IsNullOrEmpty(custom_name);
    // 兵员来源：退伍时按来源还回人口，阵亡按比例扣减
    public List<LegionPopulationContribution> population = new();
    // 义军：起义、革命时临时武装，仗打完就地解散
    public bool militia;
    // 兵种(CorpsArmSystem.Arm)：成军时按本文化科技定下，之后不自动换装，换装要花钱；-1 = 还没定(旧存档首次读到时补定)
    public int arm = -1;
    // 骑士团的军(见 PapacySystem.Orders)：骑士团自己出钱养、自己补员，不随本国动员与复员；-1 = 不是
    public long order_id = -1L;
    // 雇来的佣兵团(见 CorpsSystem.Companies)：团号，order_id 也记成它，各处照骑士团的军跳过；-1 = 不是
    public long company_id = -1L;
    // 带自己旗号出征的伯爵军(见 CorpsSystem.Banners)：哪座城的领主、哪一家(家徽照它画)，往回走了几个月；-1 = 不是
    public long banner_city_id = -1L, banner_house = -1L;
    public int homeward_months;
    public bool ShouldSerializebanner_city_id() => banner_city_id >= 0;
    public bool ShouldSerializebanner_house() => banner_house >= 0;
    public bool ShouldSerializehomeward_months() => homeward_months != 0;
    // 后勤(见 LogisticsSystem)：补给程度 0~1、上月口粮够了几成
    public float supply = 1f;
    // 本月陆上走过的地块数(月底按路程收行军费，见 CorpsSystem.PayUpkeep)
    public int march_zones;
    // 行军进度(满 1 走一块地块，见 CorpsSystem.SecondTick)
    public float march_progress;
    // 禁军(见 PalaceArmySystem)：空饷比例、忠诚、本月是否不奉诏、现任统领与上任时间(边镇也用后两项)
    public float phantom;
    public float loyalty = 100f;
    public bool refusing;
    public long commander_seen = -1L;
    public double commander_since = -1d;
    public float rations = 1f;
    // 随军带着几个月的粮(见 RationRules)，-1 = 旧档还没算过，照带满算
    public float larder = -1f;
    // 老兵经验 0~100(见 CorpsVeterancy)：打仗涨，补新兵冲淡，太平久了回落
    public float veterancy;
    // 正规军(见 RegularArmy)：是不是、操练 0~100(-1 = 旧档还没算过)、员额(战时不超过它，多征的另编征召营)；
    // levied 是战时的征召营；在外打了几个月仗；欠饷的怨气 0~100；上月欠了这支军几成饷
    public bool regular, levied;
    public float drill = -1f, quota, grudge, pay_short;
    public int field_months;
    public bool ShouldSerializeregular() => regular;
    public bool ShouldSerializelevied() => levied;
    public bool ShouldSerializequota() => quota > 0f;
    public bool ShouldSerializegrudge() => grudge > 0f;
    public bool ShouldSerializepay_short() => pay_short > 0f;
    public bool ShouldSerializefield_months() => field_months > 0;
    // 与现任统领相习 0~100(见 CorpsSystem.Bond)，-1 = 旧档还没算过；bond_general 是与谁相习(同 CorpsSystem.GeneralKey)
    public float bond = -1f;
    public long bond_general = -1L;
    // 随军的伤兵(见 CorpsSystem.Wounded)：多少人、从哪来；不算在兵力里
    public float wounded_men;
    public List<LegionPopulationContribution> wounded;
    public bool ShouldSerializewounded_men() => wounded_men > 0f;
    public bool ShouldSerializewounded() => wounded is { Count: > 0 };
    // 打过的大仗；凭哪一仗得的号(见 CorpsSystem.Feats)
    public List<CorpsFeat> feats;
    public string honor_kind, honor_place;
    public bool ShouldSerializefeats() => feats is { Count: > 0 };
    public bool ShouldSerializehonor_kind() => !string.IsNullOrEmpty(honor_kind);
    public bool ShouldSerializehonor_place() => !string.IsNullOrEmpty(honor_kind);
    // 奉着的手令(见 CorpsDirectOrders)：去哪座城；定的打法(见 CorpsTactics)
    public long order_city_id = -1L;
    public string order_tactic;
    public bool ShouldSerializeorder_city_id() => order_city_id >= 0;
    public bool ShouldSerializeorder_tactic() => !string.IsNullOrEmpty(order_tactic);
    // 被围了几个月(见 EncirclementSystem)；0 = 没被围
    public int pocket_months;
    // 跨海运兵(见 CorpsSystem.Embark/Sail)：在船上、航线(海区 id)、走到第几段、计步
    public bool embarked;
    public List<int> sea_route;
    public int sea_step;
    public int sea_tick;
    // 船走的海上路线(地块 id，第一块是所在地块；见 RoadNetwork.SeaPath)：尽量沿航线走；空表示寻不到，按海区走
    public List<int> sea_path;
    // 船靠岸的地块(目标所在那片陆地上最近的海滩，见 SeaLanding.Beachhead)，上岸后走陆路开往目标；-1 = 没有，直接到目标
    public int landing_zone_id = -1;
    // 渡海先遣军(见 FrontSystem.Assign、CorpsSystem.Detach)：整军装不下运输船时按运力分出的一支，记原军 id；-1 = 不是。
    // 不补员、不另占兵额，原军补员时把它算在内；仗打完或回到驻地就并回原军
    public long parent_id = -1L;
    // 边镇分出来入援的(见 SuppressionSystem.CallPosts)：平叛用不着了就回本镇并回去，不借给别处的仗
    public bool relief;
    // 先锋营(见 CorpsSystem.EnsureVanguard)：从本军分出来的几百名突骑死士，打仗时先登、骚扰，仗打完并回原军
    public bool vanguard;
    // 建制(见 FormationSystem)：Formations.json 里的 id；空是旧档还没定。与兵种分开，换政体、换文化、换装都不改
    public string formation = "";
    // 建制番号(范围见配置)；0 是还没编。分遣队不占番号
    public int formation_serial;
    // 收编过几支残军(见 CorpsSystem.MergeRemnants)：它们的兵额归这支军，军镇不再另征；别的军镇并来的记在 extra_posts
    public int absorbed;
    public List<long> extra_posts;
    // 附编在哪支军里(见 CorpsAttachment)：帝国成员国的小军、都督区的军随大军行止，军籍军饷仍在本国；-1 = 没有
    public long attached_to = -1L;
    // 改隶、整编前的旧称(履历)
    public List<string> former_names;
    // 边镇(见 BorderPostSystem)：常驻哪座边城、从何时起，-1 = 不是；边患从何时起平了，-1 = 没平；
    // 统领的跋扈(0~100)；被调离、不再回这支军的统领(族谱身份)
    public long border_city_id = -1L;
    public double border_since = -1d;
    public double border_calm = -1d;
    public float border_clout;
    public long border_dismissed = -1L;
    // 边镇的军号(本地化键，"镇北军"之类，立镇时定)；空 = 不是边镇
    public string border_name;
    public bool ShouldSerializeborder_name() => !string.IsNullOrEmpty(border_name);
}
