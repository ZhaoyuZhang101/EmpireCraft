using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json;
using UnityEngine;
using static EmpireCraft.Scripts.HelperFunc.OverallHelperFunc;
using EmpireCraft.Scripts.GeneralSystems;

namespace EmpireCraft.Scripts.System;
public enum SpecificClanType
{
    MalePriority,
    FemalePriority
}
public enum ClanRelation
{
    SFSM,  //同父同母
    DFSM,  //异父同母
    SFDM,  //同父异母
    SELF,  //自己
    MOM,   //直系母
    FAT,   //直系父
    MIL,   //义母
    FIL,   //义父
    CHILDS,//儿子
    CHILDD,//女儿
    CHILD, //子嗣
    LOV,   //爱人
    COB,   //小妾
    FSIBG, //堂姐妹
    FSIBB, //堂兄弟
    MSIBG, //表姐妹
    MSIBB, //表兄弟
    FUNC,  //伯伯
    FUNCL, //伯母
    FANT,  //姑姑
    FANTL, //姑父
    MUNC,  //舅舅
    MUNCL, //舅妈
    MANT,  //阿姨
    MANTL, //姨父
    FGF,   //爷爷
    FGM,   //奶奶
    MGF,   //公公
    MGM,   //婆婆
    SBG,   //侄女
    SBB,   //侄子
    SGG,   //外甥女
    SGB,   //外甥
    SDGB,  //外孙
    SDGG,  //外孙女
    SSGB,  //孙子
    SSGG,  //孙女
    FAR,   //远亲
    NONE   //无
}
public class SpecificClan
{
    public long id { get; set; }
    public string name { get; set; }
    public double established_timestamp { get; set; }
    [JsonIgnore]
    // 整族虚拟时没有实体族人，按族谱里在世族人记的物种取
    public ActorAsset asset => AllAliveMembers?.FirstOrDefault()?.asset ??
                               AssetManager.actor_library.get(SnapshotPeople()
                                   .FirstOrDefault(person => person != null && person.is_alive &&
                                                             !string.IsNullOrEmpty(person.species))?.species ?? "");
    // 在世族人(含虚拟族人)
    [JsonIgnore]
    public List<PersonalClanIdentity> LivingPeople =>
        CityPopulationSystem.AbstractPopulationEnabled ? LivingSnapshot().ToList() :
            SnapshotPeople().Where(person => person != null && person.is_alive).ToList();
    public long founder { get; set; }
    public SpecificClanType clan_sex_priority { get; set; }
    public string color { get; set; } = (new Color(0.7f, 0.8f, 0.7f)).ToHexString();
    public long ancestral_city_id { get; set; } = -1L;
    // 族长死于战乱或饥荒(无小人模式，见 VirtualGenealogySystem)：不再从虚拟族人里补族长；之后又有实体族人时清除
    public bool head_lost_to_calamity { get; set; }
    // 整族都已过世的时间(-1 = 还有在世族人)；绝嗣久了的小宗族会被族谱瘦身清掉，见 VirtualGenealogySystem
    public double extinct_since { get; set; } = -1d;
    // 平民宗族整族成为虚拟族人的时间(-1 = 还有实体族人)；沉寂太久就销户，见 VirtualGenealogySystem
    public double virtual_since { get; set; } = -1d;
    // 本宗族作为皇族统治的帝国灭亡的时间(-1 表示没有记录)，用于判定"宗室复国"的时效。
    public double empire_fall_timestamp { get; set; } = -1d;
    // 建过的那一朝是异族入主(见 DynastyOrigin)
    public bool foreign_house { get; set; }
    public bool ShouldSerializeforeign_house() => foreign_house;
    // 逊位后还在世的第一位义帝、他那一朝：死后补谥(见 RighteousEmperor.Mourn)
    public long righteous_identity { get; set; } = -1L;
    public long righteous_empire { get; set; } = -1L;
    public bool ShouldSerializerighteous_identity() => righteous_identity > 0;
    public bool ShouldSerializerighteous_empire() => righteous_identity > 0;
    // 当过统治家族(始祖宗族上记：统治过某个王国或帝国，见 VirtualGenealogySystem.IsRulingLineage)。亡国以后也不整族销户
    // (用户 2026-12-11 问"亡国皇族要不要保留"答"当然要"：宋亡赵氏、明亡朱氏都还在，复国、拥立前朝宗室才有人)
    public bool royal_lineage { get; set; }
    public bool ShouldSerializeroyal_lineage() => royal_lineage;
    // 天皇家(见 JapanCourt)：没有姓氏，族人只称名；不绝嗣
    public bool tenno_house { get; set; }
    public bool ShouldSerializetenno_house() => tenno_house;
    public long capital_city_id { get; set; }
    // 那个帝国绑的帝国法理(复国定方位用，见 RealmNamingSystem.AncestralCore)；-1 = 旧档没记
    public long history_empire_core_id { get; set; } = -1L;
    public string empire_name { get; set; }
    public float capital_city_pos_x { get; set; }
    public float capital_city_pos_y { get; set; }
    // —— 分家(见 ClanBranchSystem) ——
    // 从哪个宗族分出来的(-1 表示本身就是始祖宗族)；分支与原宗族同属一个世系
    public long parent_clan_id { get; set; } = -1L;
    // 分支的称号，如"越国支"/"苏城支"/"谈华房"
    public string branch_label { get; set; } = "";
    // 华夏姓氏合一以前分出的支脉的"氏"(见 PrehistoricClanSystem)；空 = 没有氏，称宗族的姓
    public string shi { get; set; } = "";
    // 宗族窗口手改的称呼(空 = 照姓、郡望拼)；custom_surname：族人跟着改过姓，读档修正不再按始祖、故人的姓改回去(见 ClanRename)
    public string custom_name { get; set; } = "";
    public bool ShouldSerializecustom_name() => !string.IsNullOrEmpty(custom_name);
    public bool custom_surname { get; set; }
    public bool ShouldSerializecustom_surname() => custom_surname;
    public string branch_reason { get; set; } = "";
    public double last_branch_timestamp { get; set; } = -1d;
    // 族人在各城最早定居的时间，用来判定"迁徙开基"
    public Dictionary<long, double> city_settle_since { get; set; } = new();
    // —— 世家(华夏，见 GentrySystem)：门第(0~100)、是否列为世家、列为世家的时间、郡望之城、是否算过 ——
    public float gentry_pedigree { get; set; }
    public bool gentry { get; set; }
    public double gentry_since { get; set; } = -1d;
    public long gentry_seat_city_id { get; set; } = -1L;
    public bool gentry_assessed { get; set; }
    // 上次聚部曲守城的时间(见 GentrySystem)
    public double gentry_retainers_at { get; set; } = -1d;
    // 依附的帝国(两朝并立、天下裂土时择主，见 GentrySystem.ChooseSides)
    public long gentry_patron_empire_id { get; set; } = -1L;
    // 上回灾年开仓赈济乡里的时间(见 GentrySystem.Events)
    public double gentry_relief_at { get; set; } = -1d;
    public bool ShouldSerializegentry_relief_at() => gentry_relief_at >= 0d;
    // 族众：世家连远支旁系在内的族人数(含谱上在世的；谱上只记要人，见 GentrySystem.Kin)，0 = 没有另记
    public float gentry_kin { get; set; }
    public bool ShouldSerializegentry_kin() => gentry_kin > 0f;
    // 门第走势：每年评门第时记一笔(年份、门第分取整)，留最近 80 年(见 GentrySystem.NoteTrend、宗族窗口总览)
    public List<int> pedigree_years { get; set; }
    public List<int> pedigree_values { get; set; }
    public bool ShouldSerializepedigree_years() => pedigree_years != null && pedigree_years.Count > 0;
    public bool ShouldSerializepedigree_values() => pedigree_values != null && pedigree_values.Count > 0;
    // 大事记上次记下的门第等第(1 甲 ~ 4 丁，0 = 还没记过)：离分界 2 分以上才算换了等，免得在分界上下晃时年年记
    public int gentry_noted_grade { get; set; }
    public bool ShouldSerializegentry_noted_grade() => gentry_noted_grade > 0;
    // 宗族一级的大事(列为世家、门第升降一等、家道中落)，族人生平里查不到；年年的门第流水也在内(major 为假)，各有上限(见 GentrySystem.Bonds)
    [JsonConverter(typeof(PersonalHistoryListConverter))]
    public List<PersonalHistoryRecord> clan_history { get; set; }
    public bool ShouldSerializeclan_history() => clan_history != null && clan_history.Count > 0;
    // 门第分项(官爵、先世、田产、名望、族大、年深、联姻、家资，见 GentrySystem.Part*)：上一年评的，界面画官·田·商三足，年年比较记兴衰缘由
    public List<float> gentry_parts { get; set; }
    public bool ShouldSerializegentry_parts() => gentry_parts != null && gentry_parts.Count > 0;
    // 郡望陷于外人、携族众南渡(衣冠南渡，见 GentrySystem.Commerce)：寄居之城与南渡的时间，寄居期间郡望按这座城算
    public long gentry_exile_city_id { get; set; } = -1L;
    public bool ShouldSerializegentry_exile_city_id() => gentry_exile_city_id >= 0;
    public double gentry_exile_at { get; set; } = -1d;
    public bool ShouldSerializegentry_exile_at() => gentry_exile_at >= 0d;
    // 上回分家析产的时间(见 ClanBranchSystem.Split)：那一年田产少了记作分家析产
    public double gentry_split_at { get; set; } = -1d;
    public bool ShouldSerializegentry_split_at() => gentry_split_at >= 0d;
    // 上回出钱出人扶持起兵的国家与时间(见 GentrySystem.OnRebellion)
    public long gentry_backed_kingdom_id { get; set; } = -1L;
    public bool ShouldSerializegentry_backed_kingdom_id() => gentry_backed_kingdom_id >= 0;
    // 庄园积蓄(真钱：田租、承办官办厂的分成；花在开作坊、置田、本地奢靡上，见 GentrySystem.Estate)
    public float gentry_purse { get; set; }
    public bool ShouldSerializegentry_purse() => gentry_purse > 0f;

    // 豪族：门第够、只在地方上有势力的大族(世家另有条件，见 GentrySystem.Grades)
    public bool gentry_local { get; set; }
    public bool ShouldSerializegentry_local() => gentry_local;
    // 同源各支都没人做官是从哪年起的(-1 = 有人做官)
    public double gentry_idle_since { get; set; } = -1d;
    // 西方贵族的爵级与丢了封地的时间(见 GentrySystem.Nobility、NobilityRules)
    public int noble_title { get; set; }
    public bool ShouldSerializenoble_title() => noble_title > 0;
    public double noble_lost_at { get; set; } = -1d;
    public bool ShouldSerializenoble_lost_at() => noble_lost_at >= 0d;
    public bool ShouldSerializegentry_idle_since() => gentry_idle_since >= 0d;
    // 按哪一版条件列的世家(0 = 旧档，读进来后重新过一遍)
    public int gentry_revision { get; set; }
    public bool ShouldSerializegentry_revision() => gentry_revision > 0;
    // 世家的历代宗子与世爵(见 GentrySystem.House)：同源各支共一份，记在挂世家之名的那一支
    public EmpireCraft.Scripts.Data.GentryHouse house { get; set; }
    public bool ShouldSerializehouse() => house != null;
    // 与历朝的往来：起止、历任中枢、后妃、抄没、恩怨(见 GentrySystem.Bonds)
    public List<EmpireCraft.Scripts.Data.GentryBond> bonds { get; set; }
    public bool ShouldSerializebonds() => bonds != null && bonds.Count > 0;
    // —— 谱牒(见 LineageBook) ——
    // 族谱上记的历次改姓(本姓、缘由)，复了本姓就退掉最后一条
    public List<EmpireCraft.Scripts.Data.SurnameChange> surname_changes { get; set; }
    public bool ShouldSerializesurname_changes() => surname_changes != null && surname_changes.Count > 0;
    // 上回修谱的时间(-1 = 没修过)
    public double revised_at { get; set; } = -1d;
    public bool ShouldSerializerevised_at() => revised_at >= 0d;
    // 自称出自哪一族(开国假托前朝、先师之后，豪族攀附名门；-1 = 没有)，claim_kind：dynasty / sage / house；
    // claim_at：哪年托的(开国之君只看一回，没托也记下时间)；claim_exposed_at：哪年被揭穿(-1 = 没有)
    public long claimed_clan { get; set; } = -1L;
    public bool ShouldSerializeclaimed_clan() => claimed_clan >= 0;
    public string claim_kind { get; set; } = "";
    public bool ShouldSerializeclaim_kind() => !string.IsNullOrEmpty(claim_kind);
    public double claim_at { get; set; } = -1d;
    public bool ShouldSerializeclaim_at() => claim_at >= 0d;
    public double claim_exposed_at { get; set; } = -1d;
    public bool ShouldSerializeclaim_exposed_at() => claim_exposed_at >= 0d;
    // 攀附名门已经过了名门那一回修谱、认作同宗(以后不再查)
    public bool claim_settled { get; set; }
    public bool ShouldSerializeclaim_settled() => claim_settled;
    // 先师之后(见 GentrySystem.Sage)：哪一家学说的先师(PartyIdeology 名)，先师的名字
    public string sage_school { get; set; } = "";
    public bool ShouldSerializesage_school() => !string.IsNullOrEmpty(sage_school);
    public string sage_founder { get; set; } = "";
    public bool ShouldSerializesage_founder() => !string.IsNullOrEmpty(sage_founder);

    // 姓氏体系(华夏，用户 2026-10-16 选定"姓—氏两层")：始祖宗族是"姓"(姬姓)，支脉是"氏"(鲁氏)，原版氏族是每个氏的实体；
    // 姓氏合一(郡县)以后，有氏的支脉升为新的姓(鲁氏宗族，出自姬姓)，再往下分的是郡望、房支。见 PrehistoricClanSystem
    private bool SurnameMerged() => PrehistoricClanSystem.EraOf(_lineCulture) == PrehistoricClanSystem.SurnameEra.Merged;

    // 离本支最近的"氏"(含本支，不含始祖宗族)；没有返回 null
    private string NearestShi()
    {
        SpecificClan current = this;
        var visited = new HashSet<long>();
        while (current != null && current.parent_clan_id >= 0 && visited.Add(current.id))
        {
            if (!string.IsNullOrEmpty(current.shi)) return current.shi;
            current = SpecificClanManager.Get(current.parent_clan_id);
        }
        return null;
    }

    // 作为"姓"的那一层：姓氏合一前是始祖宗族；合一后是离本支最近的有氏的支脉(没有就是始祖宗族)
    public SpecificClan SurnameRoot()
    {
        SpecificClan root = GetRootClan();
        if (!HuaxiaLine() || !SurnameMerged()) return root;
        SpecificClan current = this;
        var visited = new HashSet<long>();
        while (current != null && current != root && visited.Add(current.id))
        {
            if (!string.IsNullOrEmpty(current.shi)) return current;
            current = current.parent_clan_id >= 0 ? SpecificClanManager.Get(current.parent_clan_id) : null;
        }
        return root;
    }

    private static string SurnameOfRoot(SpecificClan root) => !string.IsNullOrEmpty(root.shi) ? root.shi : root.name;

    // 人物档案的"姓氏"一行：合一前"姬姓·鲁氏"，合一后"鲁氏(出自姬姓)"；非华夏照旧"谈氏(本宗)""谈氏·越国支"；
    // 改过姓还没复的，后面带上本姓(见 LineageBook.WithOrigin)
    public string SurnameLine() => LineageBook.WithOrigin(this, SurnameLineOwn());

    private string SurnameLineOwn()
    {
        SpecificClan top = GetRootClan();
        if (!HuaxiaLine())
            return parent_clan_id < 0 || string.IsNullOrWhiteSpace(branch_label)
                ? string.Format(LM.Get("empirecraft_actor_clan_main"), top.name)
                : string.Format(LM.Get("empirecraft_actor_clan_branch"), top.name, branch_label);
        if (!SurnameMerged()) return PremergeName(top);
        SpecificClan root = SurnameRoot();
        string line = root != top
            ? string.Format(LM.Get("clan_surname_origin"), SurnameOfRoot(root), top.name)
            : string.Format(LM.Get("clan_surname_shi"), SurnameOfRoot(root));
        return root == this || string.IsNullOrWhiteSpace(branch_label)
            ? line
            : string.Format(LM.Get("clan_branch_display"), line, branch_label);
    }

    private string PremergeName(SpecificClan top)
    {
        if (this == top || parent_clan_id < 0) return string.Format(LM.Get("clan_xing"), top.name);
        return NearestShi() is string shiName
            ? string.Format(LM.Get("clan_xing_shi"), top.name, shiName)
            : string.Format(LM.Get("clan_xing_branch"), top.name, branch_label);
    }

    // 原版氏族显示的名字(不带"氏"字)：华夏有氏的支脉(及其再分的郡望、房支)写氏，其余写宗族的姓。
    // 族人的姓不从这里取(见 ClanExtension.GetMemberSurname)
    public string VanillaClanName() => HuaxiaLine() && NearestShi() is string shiName ? shiName : name;

    // 显示名：始祖宗族是"谈宗族"，分支是"谈宗族·越国支"；华夏合一前"姬姓·鲁氏"，合一后"鲁宗族·清河支"；手改过称呼的照改的
    public string GetDisplayName()
    {
        if (!string.IsNullOrWhiteSpace(custom_name)) return custom_name;
        if (HuaxiaLine())
        {
            SpecificClan top = GetRootClan();
            if (!SurnameMerged()) return PremergeName(top);
            SpecificClan root = SurnameRoot();
            string rootName = JoinNameParts(SurnameOfRoot(root), LM.Get("specific_clan"));
            return root == this || string.IsNullOrWhiteSpace(branch_label)
                ? rootName
                : string.Format(LM.Get("clan_branch_display"), rootName, branch_label);
        }
        string clanName = JoinNameParts(name, LM.Get("specific_clan"));
        return parent_clan_id < 0 || string.IsNullOrWhiteSpace(branch_label)
            ? clanName
            : string.Format(LM.Get("clan_branch_display"), clanName, branch_label);
    }

    // 顺着 parent_clan_id 找到始祖宗族(分支链断了就停在能找到的最上面一支)
    public SpecificClan GetRootClan()
    {
        SpecificClan current = this;
        var visited = new HashSet<long>();
        while (current.parent_clan_id >= 0 && visited.Add(current.id))
        {
            SpecificClan parent = SpecificClanManager.Get(current.parent_clan_id);
            if (parent == null) break;
            current = parent;
        }
        return current;
    }

    // 分家时把人从本宗族的名册里拿走(全局索引不动，身份只是换个宗族)
    public bool TakePerson(long personId)
    {
        lock (_cacheLock)
        {
            bool removed = _cache.Remove(personId);
            if (removed) _peopleRevision++;
            return removed;
        }
    }
    [JsonIgnore]
    public List<PersonalClanIdentity> all_valid_members => CityPopulationSystem.AbstractPopulationEnabled
        ? LivingSnapshot().Where(i => i.CanHeir()).ToList() : SnapshotPeople().ToList().FindAll(i=>i.CanHeir());
    [JsonIgnore] 
    // 有实体的在世族人(虚拟族人不在其中：他们没有单位，需要时用 PersonalClanIdentity.Realize() 落成)
    public List<Actor> AllAliveMembers => (CityPopulationSystem.AbstractPopulationEnabled ? LivingSnapshot() : SnapshotPeople())
        .Where(i => i.is_alive && !i.is_virtual)
        .Select(i=>i._actor).Where(actor => actor != null).ToList();
    [JsonIgnore]
    private readonly object _cacheLock = new();
    [JsonConverter(typeof(ClanPeopleConverter))]
    public Dictionary<long, PersonalClanIdentity> _cache = new();
    private Dictionary<long, PersonalClanIdentity> _peopleSource;
    private PersonalClanIdentity[] _livingSnapshot;
    private long _peopleRevision, _livingRevision = -1;
    private int _peopleCount = -1;
    [JsonIgnore]
    public int Count => CityPopulationSystem.AbstractPopulationEnabled ? LivingSnapshot().Length : SnapshotPeople().ToList().FindAll(i=>i.is_alive).Count;
    public int CountTotal { get { if (!CityPopulationSystem.AbstractPopulationEnabled) return SnapshotPeople().ToList().Count;
        lock (_cacheLock) return _cache.Count; } }

    public void InvalidatePeople() { lock (_cacheLock) _peopleRevision++; }

    private PersonalClanIdentity[] LivingSnapshot()
    {
        lock (_cacheLock)
        {
            if (_livingSnapshot == null || !ReferenceEquals(_peopleSource, _cache) || _peopleCount != _cache.Count ||
                _livingRevision != _peopleRevision)
            {
                _livingSnapshot = _cache.Values.Where(person => person != null && person.is_alive).ToArray();
                _peopleSource = _cache; _peopleCount = _cache.Count; _livingRevision = _peopleRevision;
            }
            return _livingSnapshot;
        }
    }
    public PersonalClanIdentity GetPerson(long personId)
    {
        lock (_cacheLock)
        {
            return _cache.TryGetValue(personId, out var v) ? v : null;
        }
    }

    public PersonalClanIdentity[] SnapshotPeople()
    {
        lock (_cacheLock)
        {
            return _cache.Values.ToArray();
        }
    }

    public void Upsert(PersonalClanIdentity p)
    {
        lock (_cacheLock)
        {
            _cache[p.id] = p;
            _peopleRevision++;
        }
    }
    public void RecordHistoryEmpire(Empire empire, City capital)
    {
        if (empire == null || empire.isRekt() || capital == null || capital.isRekt()) return;
        empire_name = empire.GetEmpireName();
        // 称帝那一刻帝国还没绑帝国法理，绑完再补记(见 EmpireManager.NewEmpire)
        history_empire_core_id = EmpireCoreManager.Get(empire)?.id ?? -1L;
        capital_city_id = capital.getID();
        capital_city_pos_x = capital.city_center.x;
        capital_city_pos_y = capital.city_center.y;
    }
    public void RecordAncestralCity(City city)
    {
        if (city == null || city.isRekt()) return;
        ancestral_city_id = city.getID();
    }
    public City GetAncestralCity()
    {
        var city = World.world.cities.get(ancestral_city_id);
        if (city != null && !city.isRekt())
        {
            return city;
        }
        city = World.world.cities.get(capital_city_id);
        return city != null && !city.isRekt() ? city : null;
    }
    public bool HasAncestralCity()
    {
        return GetAncestralCity() != null;
    }
    public (string name, Vector2 pos, City city) GetHistoryEmpire()
    {
        var empireName = empire_name;
        var pos = new  Vector2(capital_city_pos_x, capital_city_pos_y);
        var city = World.world.cities.get(capital_city_id);
        return (empireName, pos, city);
    }
    public bool HasHistoryEmpire()
    {
        return !string.IsNullOrEmpty(empire_name);
    }
    public List<(ClanRelation, PersonalClanIdentity)> GetChildren(PersonalClanIdentity identity)
    {
        var children = new List<(ClanRelation, PersonalClanIdentity)>();
        if (identity == null) return children;
        foreach (var childId in identity.children)
        {
            var child = SpecificClanManager.getPerson(childId);
            if (child != null && child.specific_clan_id == this.id)
            {
                ClanRelation rel = child.isMale() ? ClanRelation.CHILDS : ClanRelation.CHILDD;
                children.Add((rel, child));
            }
        }
        return children;
    }

    public void newSpecificClan(Actor actor)
    {
        _cache = new Dictionary<long, PersonalClanIdentity>();
        Clan clan = actor.clan;
        id = IdGenerator.NextId();
        name = clan.GetMemberSurname();
        established_timestamp = World.world.getCurWorldTime();
        clan_sex_priority = judgeMalePriority(actor) ? SpecificClanType.MalePriority : SpecificClanType.FemalePriority;
        clan.SetSpecificClan(this);
        color = ColorSelector.NextColor();
        RecordAncestralCity(SpecificClanManager.GetOriginCity(actor));
    }

    private bool judgeMalePriority(Actor actor)
    {
        if (actor.hasCulture())
        {
            if (actor.culture.hasTrait("patriarchy"))
            {
                return true;
            }
            if (actor.culture.hasTrait("matriarchy"))
            {
                return false;
            }
        }
        return true;
    }

    // 华夏一系(制度线属华夏的文化)宗法父系，只传男(用户 2026-10-14："不会存在女帝，尤其是华夏，至少继承法不会支持")：
    // 不论原版文化有没有长出"母系"特质(原版特质随机，以前华夏宗族也会成了女性优先，女儿即位成了女帝、儿子反倒不能继承)。
    // 按始祖(没有就按任一族人)的文化认，算一次记下；旧档里已是女性优先的华夏宗族读档后同样按父系
    public bool isMalePriority()
    {
        if (Patrilineal()) return true;
        return clan_sex_priority == SpecificClanType.MalePriority;
    }

    [JsonIgnore] private bool? _patrilineal;
    [JsonIgnore] private string _lineCulture;

    // 华夏一系宗法父系(见 isMalePriority、SurnameInheritanceSystem)；本文化还在母系氏族阶段时不算(见 Matrilineal)
    public bool Patrilineal() => HuaxiaLine() && !PrehistoricClanSystem.IsMatrilineal(_lineCulture);

    // 华夏一系的母系氏族阶段：孩子入母亲的氏族、随母姓(见 PrehistoricClanSystem)
    public bool Matrilineal() => HuaxiaLine() && PrehistoricClanSystem.IsMatrilineal(_lineCulture);

    private bool HuaxiaLine()
    {
        if (_patrilineal.HasValue) return _patrilineal.Value;
        string culture = SpecificClanManager.getPerson(founder)?.culture;
        if (string.IsNullOrEmpty(culture)) culture = LivingPeople?.FirstOrDefault(person => !string.IsNullOrEmpty(person?.culture))?.culture;
        if (string.IsNullOrEmpty(culture)) return false;
        try
        {
            _patrilineal = InstitutionSystem.GetCultureLine(culture) == "Huaxia";
            _lineCulture = culture;
        }
        catch
        {
            _patrilineal = false;
        }
        return _patrilineal.Value;
    }
    public void addActor(Actor actor, bool is_concubines= false)
    {
        if (actor == null || actor.IsWarMachine()) return;
        if (!actor.HasSpecificClan())
        {
            PersonalClanIdentity pci = actor.InitialPersonalIdentity(this);
            pci.is_concubine = is_concubines;
            if (pci.is_main)
            {
                if (actor.getChildren().Any())
                {
                    foreach (var child in actor.getChildren())
                    {
                        child.setClan(pci._actor.clan);
                        pci.addChild(child, true, recordHistory: false);
                    }
                }
            }
        }
    }
    public void removeActor(PersonalClanIdentity identity)
    {
        lock (_cacheLock)
        {
            _cache.Remove(identity.id);
            _peopleRevision++;
        }
        SpecificClanManager._globalPersonLookup.Remove(identity.id);
        SpecificClanManager._actorToPersonLookup.Remove(identity.actor_id);

        if (identity.is_alive)
        {
            identity._actor?.RemoveSpecificClan();
        }
    }

    public void checkDispose()
    {
        // if (!SnapshotPeople().ToList().FindAll(i=>i.is_alive).Any())
        // {
        //     dispose();
        //     SpecificClanManager.RemoveClan(id);
        // }
    }
    public void dispose() 
    {
        foreach (var actor in SnapshotPeople().ToList()) 
        {
            if (actor.is_alive)
            {
                Actor iActor = World.world.units.get(actor.actor_id);
                if (iActor != null)
                {
                    iActor.RemoveSpecificClan();
                }
            }
        }

        lock (_cacheLock)
        {
            foreach (var id in _cache.Keys)
            {
                SpecificClanManager._globalPersonLookup.Remove(id);
            }
            foreach (var pci in _cache.Values)
            {
                SpecificClanManager._actorToPersonLookup.Remove(pci.actor_id);
            }
            _cache.Clear();
            _peopleRevision++;
        }
    }
}

public static class SpecificClanManager
{
    private static readonly object _clansLock = new();
    public static List<SpecificClan> _specificClans = new List<SpecificClan>();
    public static Dictionary<long, PersonalClanIdentity> _globalPersonLookup = new Dictionary<long, PersonalClanIdentity>();
    public static Dictionary<long, PersonalClanIdentity> _actorToPersonLookup = new Dictionary<long, PersonalClanIdentity>();

    // ---- 原版记下的父母 ----
    // 原版单位身上记着父母的单位 id(parent_id_1/2)，父母死了、转成虚拟族人(实体已移除)也还在。
    // 以前入谱只认 getParents() 找得到的在世实体父母：无小人模式下父母常已转为虚拟族人或过世，
    // 孩子就记不上父亲，从此和祖上断开(皇子、藩王的后代也一样)。这里按记下的 id 去族谱里找(含已故的人)
    // 读档时整表建好(见 RebuildCache)；之后查不到才重建，且至多每 RebuildSeconds 秒一次。
    // 以前查不到就按族谱人数变没变来重建：读档后在世表里只有活人，读档前过世的人(先帝、旧储君、父母)一查就落空，
    // 族谱人数又几乎每帧在变(添丁、入谱、瘦身)，于是差不多每帧整谱重扫一遍——旧档族谱几万人，一直卡(玩家 2026-12-09"旧存档会很卡")
    private static readonly Dictionary<long, PersonalClanIdentity> _anyActorLookup = new();
    private static int _anyActorLookupCount = -1;
    private static float _anyActorRebuiltAt = float.NegativeInfinity;
    private const float RebuildSeconds = 10f;

    public static PersonalClanIdentity PersonByActorId(long actorId)
    {
        if (actorId <= 0) return null;
        if (_actorToPersonLookup.TryGetValue(actorId, out PersonalClanIdentity person) && person != null) return person;
        if (_anyActorLookup.TryGetValue(actorId, out person) && Current(person)) return person;
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (_anyActorLookupCount != _globalPersonLookup.Count && now - _anyActorRebuiltAt >= RebuildSeconds)
        {
            RebuildAnyActorLookup();
            _anyActorRebuiltAt = now;
            if (_anyActorLookup.TryGetValue(actorId, out person) && Current(person)) return person;
        }
        return null;
    }

    // 瘦身删掉的人还留在表里时不认
    private static bool Current(PersonalClanIdentity person) =>
        person != null && _globalPersonLookup.TryGetValue(person.id, out PersonalClanIdentity current) && ReferenceEquals(current, person);

    // 单位编号 → 族谱身份(含已故、虚拟的；同一编号在世的优先)
    private static void RebuildAnyActorLookup()
    {
        _anyActorLookup.Clear();
        foreach (PersonalClanIdentity identity in _globalPersonLookup.Values)
        {
            if (identity == null || identity.actor_id <= 0) continue;
            if (!_anyActorLookup.TryGetValue(identity.actor_id, out PersonalClanIdentity seen) || !seen.is_alive && identity.is_alive)
                _anyActorLookup[identity.actor_id] = identity;
        }
        _anyActorLookupCount = _globalPersonLookup.Count;
    }

    // 这个单位的父母在族谱里的身份(在世实体父母优先，其次按原版记下的父母 id 找，含已故、虚拟的)
    public static List<PersonalClanIdentity> RecordedParents(Actor actor)
    {
        var result = new List<PersonalClanIdentity>();
        if (actor?.data == null) return result;
        try
        {
            foreach (Actor parent in actor.getParents())
            {
                PersonalClanIdentity identity = parent?.GetPersonalIdentity();
                if (identity != null && !result.Contains(identity)) result.Add(identity);
            }
        }
        catch
        {
            // 原版找父母失败就只看记下的 id
        }
        // 原版记下的父母(属性，以前按字段名反射找不到)
        foreach (long id in new[] { actor.data.parent_id_1, actor.data.parent_id_2 })
        {
            if (id <= 0) continue;
            PersonalClanIdentity identity = PersonByActorId(id);
            if (identity != null && identity.actor_id != actor.getID() && !result.Contains(identity)) result.Add(identity);
        }
        return result;
    }

    // 把人挪到另一个宗族(族谱身份不变)，有实体的原版氏族也跟过去(找这一族里有实体的人的氏族)
    public static void MoveToClan(PersonalClanIdentity person, SpecificClan target)
    {
        if (person == null || target == null || person.specific_clan_id == target.id) return;
        person._specificClan?.TakePerson(person.id);
        person.specific_clan_id = target.id;
        target.Upsert(person);
        Actor actor = person.is_alive && !person.is_virtual ? person._actor : null;
        if (actor?.data == null || actor.isRekt()) return;
        actor.SetPersonalIdentity(person);
        SyncVanillaClan(actor);
    }

    // 原版氏族跟着宗族走(人物档案里"氏族"与"宗族"一致)：挪进对应这个宗族的原版氏族；
    // 一个都没有(族人都没有实体、原来的氏族已散)就以本人为始祖新立一个，对应到这个宗族(按姓起名，如"公氏")
    public static void SyncVanillaClan(Actor actor, Dictionary<long, Clan> cache = null)
    {
        if (actor?.data == null || actor.isRekt() || actor.hasDied()) return;
        SpecificClan specific = actor.GetSpecificClan();
        if (specific == null || actor.clan != null && actor.clan.GetSpecificClan() == specific) return;
        try
        {
            Clan target = VanillaClanOf(specific, actor, cache);
            if (target == null)
            {
                target = World.world.clans.newClan(actor, true);
                if (target == null) return;
                target.SetSpecificClan(specific);
                SpecificClanManager.SyncVanillaClanName(target);
                if (cache != null) cache[specific.id] = target;
            }
            if (actor.clan != target) actor.setClan(target);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][族谱] 同步原版氏族失败: {exception.Message}");
        }
    }

    private static Clan VanillaClanOf(SpecificClan specific, Actor except, Dictionary<long, Clan> cache)
    {
        if (cache != null && cache.TryGetValue(specific.id, out Clan cached) && cached?.data != null && !cached.isRekt())
            return cached;
        Clan found = specific.AllAliveMembers.Where(member => member != except && member.clan != null)
            .Select(member => member.clan).FirstOrDefault(clan => clan.GetSpecificClan() == specific);
        if (found == null && cache == null)
            foreach (Clan clan in World.world.clans.list)
                if (clan?.data != null && !clan.isRekt() && clan.GetSpecificClan() == specific)
                {
                    found = clan;
                    break;
                }
        if (found != null && cache != null) cache[specific.id] = found;
        return found;
    }

    // 把记下的父母接回族谱(父亲、母亲各接一位；已有的不动)，返回是否接上了
    public static bool LinkRecordedParents(Actor actor, PersonalClanIdentity child)
    {
        if (actor == null || child == null) return false;
        bool linked = false;
        foreach (PersonalClanIdentity parent in RecordedParents(actor))
        {
            if (parent == null || parent.id == child.id) continue;
            if (parent.sex == ActorSex.Male ? child.father > 0 : child.mother > 0) continue;
            child.setParent(parent, recordHistory: false);
            linked = true;
        }
        return linked;
    }

    public static void RebuildCache()
    {
        lock (_clansLock)
        {
            _globalPersonLookup.Clear();
            _actorToPersonLookup.Clear();
            foreach (var sc in _specificClans)
            {
                foreach (var pci in sc.SnapshotPeople())
                {
                    _globalPersonLookup[pci.id] = pci;
                    if (pci.is_alive)
                    {
                        _actorToPersonLookup[pci.actor_id] = pci;
                    }
                    pci.children.Clear();
                }
            }
            RebuildAnyActorLookup();
            _anyActorRebuiltAt = UnityEngine.Time.realtimeSinceStartup;
            foreach (var sc in _specificClans)
            {
                foreach (var pci in sc.SnapshotPeople())
                {
                    if (pci.father != -1L && _globalPersonLookup.TryGetValue(pci.father, out var fatherPci))
                    {
                        if (!fatherPci.children.Contains(pci.id))
                            fatherPci.children.Add(pci.id);
                    }
                    if (pci.mother != -1L && _globalPersonLookup.TryGetValue(pci.mother, out var motherPci))
                    {
                        if (!motherPci.children.Contains(pci.id))
                            motherPci.children.Add(pci.id);
                    }
                }
            }
            foreach (PersonalClanIdentity pci in _globalPersonLookup.Values)
            {
                pci.related_history_records = new List<PersonalHistoryRecord>();
            }
            foreach (PersonalClanIdentity owner in _globalPersonLookup.Values)
            {
                foreach (PersonalHistoryRecord record in owner.personal_history ?? new List<PersonalHistoryRecord>())
                {
                    record.owner_personal_identity_id = owner.id;
                    PersonalClanIdentity related = record.related_personal_identity_id > 0
                        ? getPerson(record.related_personal_identity_id)
                        : record.related_actor_id > 0 && _actorToPersonLookup.TryGetValue(record.related_actor_id, out var actorIdentity)
                            ? actorIdentity
                            : null;
                    related?.AddRelatedHistoryRecord(record);
                }
            }
        }
    }

    public static SpecificClan newSpecificClan(Actor actor, bool show_log = false)
    {
        SpecificClan specificClan = new SpecificClan();
        specificClan.newSpecificClan(actor);
        AddClan(specificClan);
        specificClan.addActor(actor);
        if (actor.hasClan())
        {
            foreach (var member in actor.clan.units.ToList())
            {
                if (member != actor)
                {
                    specificClan.addActor(member);
                }
            }
        }
        specificClan.founder = actor.GetPersonalIdentity().id;
        // 原始群、母系氏族阶段新立的氏族取带女字旁的古姓，始祖随之改姓(见 PrehistoricClanSystem)
        string clanCulture = TechnologySystem.GetCultureOf(actor);
        if (PrehistoricClanSystem.AncientNaming(clanCulture) &&
            PrehistoricClanSystem.PickAncientSurname(clanCulture) is string ancient)
        {
            specificClan.name = ancient;
            SurnameInheritanceSystem.ApplySurname(actor.GetPersonalIdentity(), specificClan.name);
            if (actor.clan?.data != null) actor.clan.data.name = JoinNameParts(ancient, LM.Get("Clan"));
        }
        if (show_log)
        {
            TranslateHelper.LogOfficerBuildSpecificClan(actor, specificClan);
        }
        return specificClan;
    }

    public static City GetOriginCity(Actor actor)
    {
        if (actor == null) return null;
        if (actor.hasCity()) return actor.city;
        if (actor.current_tile != null && actor.current_tile.hasCity()) return actor.current_tile.zone_city;
        if (actor.getParents().Any())
        {
            foreach (var parent in actor.getParents())
            {
                if (parent != null && parent.hasCity())
                {
                    return parent.city;
                }
            }
        }
        return null;
    }

    public static List<(ClanRelation, PersonalClanIdentity)> FindAllRelations(PersonalClanIdentity self)
    {
        var relations = new List<(ClanRelation, PersonalClanIdentity)>();
        if (self == null) return relations;

        // Parents
        var father = getPerson(self.father);
        if (father != null) relations.Add((ClanRelation.FAT, father));
        var mother = getPerson(self.mother);
        if (mother != null) relations.Add((ClanRelation.MOM, mother));
        
        // In-laws
        var fil = getPerson(self.father_in_law);
        if (fil != null) relations.Add((ClanRelation.FIL, fil));
        var mil = getPerson(self.mother_in_law);
        if (mil != null) relations.Add((ClanRelation.MIL, mil));

        // Lover
        if (self.hasLover())
        {
            var lover = getPerson(self.lover.identity);
            if (lover != null) relations.Add((ClanRelation.LOV, lover));
        }
        
        // Concubines
        foreach (var c in self.concubines)
        {
            var cob = getPerson(c.identity);
            if (cob != null) relations.Add((ClanRelation.COB, cob));
        }

        // Children
        relations.AddRange(getChildren(self));

        // Siblings
        relations.AddRange(GetSiblingsWithRelation(self));

        // Grandparents
        relations.AddRange(GetFatherGrandGeneration(self));
        relations.AddRange(GetMotherGrandGeneration(self));

        // Uncles/Aunts
        relations.AddRange(GetFatherGreatGeneration(self));
        relations.AddRange(GetMotherGreatGeneration(self));

        // Cousins
        relations.AddRange(GetFatherSameGeneration(self));
        relations.AddRange(GetMotherSameGeneration(self));

        // Nephews/Nieces
        relations.AddRange(GetSiblingChildGeneration(self));

        // Grandchildren
        relations.AddRange(GetGrandChildren(self));

        return relations;
    }
    public static List<(ClanRelation, PersonalClanIdentity)> GetSiblingsWithRelation(PersonalClanIdentity identity)
    {
        var siblings = new List<(ClanRelation, PersonalClanIdentity)>();
        if (identity == null) return siblings;
        PersonalClanIdentity father = getPerson(identity.father);
        PersonalClanIdentity mother = getPerson(identity.mother);
        var selfId = identity.id;

        if (father != null)
        {
            foreach (var child in SpecificClanManager.getChildren(father))
            {
                var sibling = child.Item2;
                if (sibling != null && sibling.id != selfId)
                {
                    if (sibling.mother == identity.mother)
                        siblings.Add((ClanRelation.SFSM, sibling)); // 同父同母
                    else
                        siblings.Add((ClanRelation.SFDM, sibling)); // 同父异母
                }
            }
        }
        if (mother != null)
        {
            foreach (var child in SpecificClanManager.getChildren(mother))
            {
                var sibling = child.Item2;
                if (sibling != null && sibling.id != selfId)
                {
                    if (sibling.father != identity.father)
                        siblings.Add((ClanRelation.DFSM, sibling)); // 同母异父
                }
            }
        }
        return siblings;
    }    
    
    public static List<(ClanRelation, PersonalClanIdentity)> GetGrandChildren(PersonalClanIdentity identity)
    {
        var grandChildrenResult = new List<(ClanRelation, PersonalClanIdentity)>();
        if (identity == null) return grandChildrenResult;
        var children = SpecificClanManager.getChildren(identity);
        foreach (var child in children)
        {
            var grandChildren = SpecificClanManager.getChildren(child.Item2);
            foreach (var grandChild in grandChildren)
            {
                if (!grandChildrenResult.Contains(grandChild))
                {
                    if (child.Item2.is_main)
                    {
                        if (grandChild.Item2.isMale())
                        {
                            grandChildrenResult.Add((ClanRelation.SSGB, grandChild.Item2));
                        }
                        else
                        {
                            grandChildrenResult.Add((ClanRelation.SSGG, grandChild.Item2));
                        }
                    }
                    else
                    {
                        if (grandChild.Item2.isMale())
                        {
                            grandChildrenResult.Add((ClanRelation.SDGB, grandChild.Item2));
                        }
                        else
                        {
                            grandChildrenResult.Add((ClanRelation.SDGG, grandChild.Item2));
                        }
                    }
                }
            }
        }
        return grandChildrenResult;
    }

    public static List<(ClanRelation relation, PersonalClanIdentity pci)> GetFatherGrandGeneration(PersonalClanIdentity identity)
    {
        var relatives = new List<(ClanRelation, PersonalClanIdentity)>();
        if (identity == null) return relatives;
        // —— 1. 父系祖父母 ——
        var father = getPerson(identity.father);
        if (father != null)
        {
            if (father.father > 0)
            {
                var pgf = getPerson(father.father);
                if (pgf != null) relatives.Add((ClanRelation.FGF, pgf));
            }
            if (father.mother > 0)
            {
                var pgm = getPerson(father.mother);
                if (pgm != null) relatives.Add((ClanRelation.FGM, pgm));
            }
        }
        return relatives;
    }

    public static List<(ClanRelation relation, PersonalClanIdentity pci)> GetMotherGrandGeneration(PersonalClanIdentity identity)
    {
        var relatives = new List<(ClanRelation, PersonalClanIdentity)>();
        if (identity == null) return relatives;
        // —— 2. 母系祖父母 ——
        var mother = getPerson(identity.mother);
        if (mother != null)
        {
            if (mother.father > 0)
            {
                var mgf = getPerson(mother.father);
                if (mgf != null) relatives.Add((ClanRelation.MGF, mgf));
            }
            if (mother.mother > 0)
            {
                var mgm = getPerson(mother.mother);
                if (mgm != null) relatives.Add((ClanRelation.MGM, mgm));
            }
        }
        return relatives;
    }

    public static List<(ClanRelation relation, PersonalClanIdentity pci)> GetFatherGreatGeneration(PersonalClanIdentity identity)
    {
        var relatives = new List<(ClanRelation, PersonalClanIdentity)>();
        if (identity == null) return relatives;
        var clan = identity._specificClan;
        if (clan == null) return relatives;
        var father = getPerson(identity.father);
        // —— 3. 父系伯叔 & 姑（father的兄弟姐妹） ——
        if (father != null && father.father > 0)
        {
            var members = GetSiblingsWithRelation(father);
            foreach (var rPci in members)
            {
                // 男性 -> 伯叔（FUNC），女性 -> 姑（FANT）
                if (rPci.Item2.sex == ActorSex.Male) 
                    relatives.Add((ClanRelation.FUNC, rPci.Item2));
                else 
                    relatives.Add((ClanRelation.FANT, rPci.Item2));
            }
        }
        return relatives;
    }

    public static List<(ClanRelation relation, PersonalClanIdentity pci)> GetMotherGreatGeneration(PersonalClanIdentity identity)
    {
        var relatives = new List<(ClanRelation, PersonalClanIdentity)>();
        if (identity == null) return relatives;
        var clan = identity._specificClan;
        if (clan == null) return relatives;
        var mother = getPerson(identity.mother);
        // —— 4. 母系舅 & 姨（mother的兄弟姐妹） ——
        if (mother != null && mother.father > 0)
        {
            var members = GetSiblingsWithRelation(mother);
            foreach (var rPci in members)
            {
                // 男性 -> 舅舅（MUNC），女性 -> 姨（MANT）
                if (rPci.Item2.sex == ActorSex.Male) 
                    relatives.Add((ClanRelation.MUNC, rPci.Item2));
                else 
                    relatives.Add((ClanRelation.MANT, rPci.Item2));
            }
        }
        return relatives;
    }

    public static List<(ClanRelation relation, PersonalClanIdentity pci)> GetFatherSameGeneration(PersonalClanIdentity identity)
    {
        var relatives = new List<(ClanRelation, PersonalClanIdentity)>();
        if (identity == null) return relatives;
        var clan = identity._specificClan;
        if (clan == null) return relatives;
        var father = getPerson(identity.father);
        // —— 5. 堂兄弟／姐妹（父系哥哥弟弟的子女） ——
        if (father != null && father.father > 0)
        {
            var fSiblings = GetSiblingsWithRelation(father);
            foreach (var rPci in fSiblings)
            {
                var kids = SpecificClanManager.getChildren(rPci.Item2);
                foreach (var rPciKid in kids)
                {
                    // 性别决定男表/女表
                    if (rPciKid.Item2.sex == ActorSex.Male) 
                        relatives.Add((ClanRelation.FSIBB, rPciKid.Item2));
                    else 
                        relatives.Add((ClanRelation.FSIBG, rPciKid.Item2));
                }

            }
        }
        return relatives;
    }

    public static List<(ClanRelation relation, PersonalClanIdentity pci)> GetMotherSameGeneration(PersonalClanIdentity identity)
    {
        var relatives = new List<(ClanRelation, PersonalClanIdentity)>();
        if (identity == null) return relatives;
        var clan = identity._specificClan;
        if (clan == null) return relatives;
        var mother = getPerson(identity.mother);
        // —— 6. 表兄弟／姐妹（母系姐舅的子女） ——
        if (mother != null && mother.father > 0)
        {
            var mSiblings = GetSiblingsWithRelation(mother);
            foreach (var rPci in mSiblings)
            {
                var kids = SpecificClanManager.getChildren(rPci.Item2);
                foreach (var rPciKid in kids)
                {

                    if (rPciKid.Item2.sex == ActorSex.Male)
                        relatives.Add((ClanRelation.MSIBB, rPciKid.Item2));
                    else
                        relatives.Add((ClanRelation.MSIBG, rPciKid.Item2));
                }
            }
        }
        return relatives;
    }

    public static List<(ClanRelation relation, PersonalClanIdentity pci)> GetSiblingChildGeneration(PersonalClanIdentity identity)
    {
        var relatives = new List<(ClanRelation, PersonalClanIdentity)>();
        if (identity == null) return relatives;

        // 先拿到所有兄弟姐妹
        var siblings = GetSiblingsWithRelation(identity);
        foreach (var (sibRel, sibPci) in siblings)
        {
            if (sibPci == null) continue;

            // 再拿兄弟/姐妹的孩子
            var kids = SpecificClanManager.getChildren(sibPci);
            foreach (var (_, childPci) in kids)
            {
                if (childPci == null) continue;

                ClanRelation r;
                // 兄（Male） -> 侄子/侄女
                if (sibPci.sex == ActorSex.Male)
                    r = childPci.sex == ActorSex.Male ? ClanRelation.SBB : ClanRelation.SBG;
                // 姐（Female） -> 外甥/外甥女
                else
                    r = childPci.sex == ActorSex.Male ? ClanRelation.SGB : ClanRelation.SGG;

                relatives.Add((r, childPci));
            }
        }

        return relatives;
    }
    public static ClanRelation CalcRelation(PersonalClanIdentity self, PersonalClanIdentity target)
    {
        if (self == null || target == null) return ClanRelation.NONE;
        // 同一个人
        if (self.id == target.id) return ClanRelation.SELF;

        var clan = Get(self.specific_clan_id);
        if (clan == null) return ClanRelation.NONE;

        // 配偶
        if (self.hasLover() && self.lover.identity == target.id)
            return ClanRelation.LOV;
        // 小妾/男宠
        if (self.concubines.Any(c => c.identity == target.id))
            return ClanRelation.COB;

        // 父母
        if (self.father == target.id) return ClanRelation.FAT;
        if (self.mother == target.id) return ClanRelation.MOM;
        // 义父/义母
        if (self.father_in_law == target.id) return ClanRelation.FIL;
        if (self.mother_in_law == target.id) return ClanRelation.MIL;

        // 子女
        foreach (var (rel, pci) in getChildren(self))
            if (pci.id == target.id) return rel;

        // 兄弟姐妹
        foreach (var (rel, pci) in GetSiblingsWithRelation(self))
            if (pci.id == target.id) return rel;

        // 侄/外甥辈
        foreach (var (rel, pci) in GetSiblingChildGeneration(self))
            if (pci.id == target.id) return rel;

        // 祖父母辈
        foreach (var (rel, pci) in GetFatherGrandGeneration(self))
            if (pci.id == target.id) return rel;
        foreach (var (rel, pci) in GetMotherGrandGeneration(self))
            if (pci.id == target.id) return rel;

        // 叔伯（姑舅）辈
        foreach (var (rel, pci) in GetFatherGreatGeneration(self))
            if (pci.id == target.id) return rel;
        foreach (var (rel, pci) in GetMotherGreatGeneration(self))
            if (pci.id == target.id) return rel;

        // 堂/表兄弟姐妹辈
        foreach (var (rel, pci) in GetFatherSameGeneration(self))
            if (pci.id == target.id) return rel;
        foreach (var (rel, pci) in GetMotherSameGeneration(self))
            if (pci.id == target.id) return rel;
        //孙辈
        foreach (var (rel, pci) in GetGrandChildren(self))
            if (pci.id == target.id) return rel;

        // 最终默认无关系
        return ClanRelation.NONE;
    }

    public static void addSpecificClans(SpecificClan sc)
    {
        if (!_specificClans.Contains(sc))
        {
            _specificClans.Add(sc);
        }
    }
    // 读档修复配偶记录(以前嫁娶时会覆盖对方原有的配偶，留下双方对不上的记录)，返回修正的条数：
    //   · 妾室名单里，记录的丈夫不是此人的、与此人同性的(旧档误纳)，移出名单；
    //   · 妾：丈夫的妾室名单里没有她——其实是正妻就改正标记，否则清掉这条失效记录；
    //   · 正妻/正夫：双方互指则无误；对方没有配偶就补上回指；对方与第三人互指，说明这边是被覆盖的旧记录，清掉；
    //     对方指向的第三人没有回指，说明对方的记录失效，改为与这边互指。
    public static int RepairSpouseRecords()
    {
        List<PersonalClanIdentity> people;
        lock (_clansLock) people = _globalPersonLookup.Values.ToList();
        int fixes = 0;
        foreach (PersonalClanIdentity husband in people)
        {
            if (husband.concubines == null || husband.concubines.Count == 0) continue;
            fixes += husband.concubines.RemoveAll(entry =>
            {
                PersonalClanIdentity concubine = getPerson(entry.identity);
                return concubine == null || concubine.id == husband.id || concubine.sex == husband.sex || concubine.lover.identity != husband.id;
            });
        }
        foreach (PersonalClanIdentity person in people)
        {
            if (!person.hasLover()) continue;
            PersonalClanIdentity partner = getPerson(person.lover.identity);
            if (partner == null || partner.id == person.id)
            {
                ClearLover(person);
                fixes++;
                continue;
            }
            bool listedAsConcubine = partner.concubines?.Any(entry => entry.identity == person.id) == true;
            if (person.is_concubine)
            {
                if (listedAsConcubine) continue;
                if (partner.lover.identity == person.id) person.is_concubine = false;
                else ClearLover(person);
                fixes++;
                continue;
            }
            if (partner.lover.identity == person.id) continue;
            fixes++;
            if (listedAsConcubine)
            {
                person.is_concubine = true;
                continue;
            }
            if (!partner.hasLover())
            {
                partner.lover = (person.specific_clan_id, person.id);
                continue;
            }
            PersonalClanIdentity third = getPerson(partner.lover.identity);
            if (third != null && third.lover.identity == partner.id) ClearLover(person);
            else partner.lover = (person.specific_clan_id, person.id);
        }
        return fixes;
    }

    private static void ClearLover(PersonalClanIdentity person)
    {
        person.lover = (-1L, -1L);
        person.is_concubine = false;
    }

    public static PersonalClanIdentity getPerson(long identity_id)
    {
        if (_globalPersonLookup.TryGetValue(identity_id, out var pci))
        {
            return pci;
        }
        return null;
    }
    
    // 写：所有对 _specificClans 的 Add/Remove/Clear 必须同一把锁保护
    // 原版氏族的名字跟着宗族、支脉走：华夏姬姓分出的鲁氏，原版氏族就叫"鲁氏"
    public static void SyncVanillaClanName(Clan clan)
    {
        SpecificClan specific = clan?.data == null ? null : clan.GetSpecificClan();
        string shown = specific?.VanillaClanName();
        if (string.IsNullOrWhiteSpace(shown)) return;
        string expected = JoinNameParts(shown, LM.Get("Clan"));
        if (clan.data.name != expected) clan.data.name = expected;
    }

    public static int SyncAllVanillaClanNames()
    {
        if (World.world?.clans?.list == null) return 0;
        int changed = 0;
        foreach (Clan clan in World.world.clans.list.ToList())
        {
            string before = clan?.data?.name;
            SyncVanillaClanName(clan);
            if (clan?.data != null && clan.data.name != before) changed++;
        }
        return changed;
    }

    // 现有各氏族的名字(取古姓时避开已用的)
    public static HashSet<string> ClanNames()
    {
        var names = new HashSet<string>();
        lock (_clansLock)
            foreach (SpecificClan clan in _specificClans)
                if (!string.IsNullOrEmpty(clan?.name)) names.Add(clan.name);
        return names;
    }

    public static void AddClan(SpecificClan clan)
    {
        lock (_clansLock) _specificClans.Add(clan);
    }
    public static void RemoveClan(long id)
    {
        lock (_clansLock)
        {
            bool indexed = ClanIndexCurrent();
            List<SpecificClan> kin = DetachLineages(c => c.id == id);
            int removed = _specificClans.RemoveAll(c => c.id == id);
            if (removed > 0)
            {
                if (indexed)
                {
                    _clanIndex.Remove(id);
                    _clanIndexCount = _specificClans.Count;
                }
                else _clanIndexCount = -1;
            }
            ReattachLineages(kin);
        }
    }

    // 索引这会儿同列表对得上(个数一样、还是那张表)：删的时候跟着删就行，不必整本重编
    private static bool ClanIndexCurrent() =>
        _clanIndexCount == _specificClans.Count && ReferenceEquals(_clanIndexList, _specificClans);

    // 一次删掉一批宗族(族谱瘦身用，逐个 RemoveClan 是平方复杂度)
    public static void RemoveClans(HashSet<long> ids)
    {
        if (ids == null || ids.Count == 0) return;
        lock (_clansLock)
        {
            bool indexed = ClanIndexCurrent();
            List<SpecificClan> kin = DetachLineages(c => ids.Contains(c.id));
            if (_specificClans.RemoveAll(c => c == null || ids.Contains(c.id)) > 0)
            {
                if (indexed)
                {
                    foreach (long id in ids) _clanIndex.Remove(id);
                    _clanIndexCount = _specificClans.Count;
                }
                else _clanIndexCount = -1;
            }
            ReattachLineages(kin);
        }
    }
    public static void removePerson(PersonalClanIdentity pci)
    {
        foreach (var sc in _specificClans)
        {
            if (pci != null)
            {
                sc.removeActor(pci);
            }
        }
    }

    public static List<(ClanRelation, PersonalClanIdentity)> getChildren(PersonalClanIdentity identity)
    {
        var identityWithRelation = new List<(ClanRelation, PersonalClanIdentity)>();
        if (identity == null) return identityWithRelation;
        foreach (var childId in identity.children)
        {
            var child = getPerson(childId);
            if (child != null)
            {
                ClanRelation rel = child.isMale() ? ClanRelation.CHILDS : ClanRelation.CHILDD;
                identityWithRelation.Add((rel, child));
            }
        }
        return identityWithRelation;
    }

    public static void CheckSpecificClan(this Actor actor, bool show_log = false)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(actor)) return;
        if (actor.isRekt()||actor.hasDied()) return;
        if (!actor.hasClan())
        {
            try
            {
                World.world.clans.newClan(actor, true);
            }
            catch
            {
                return;
            }
        }
        PersonalClanIdentity currentIdentity = actor.GetPersonalIdentity();
        if (currentIdentity != null) return;
        if (actor.HasSpecificClan()) actor.RemoveSpecificClan();

        // Reuse saved identity and clan links before creating a new specific clan. This
        // prevents uninitialized children from splitting away from their parent's house.
        if (_actorToPersonLookup.TryGetValue(actor.getID(), out var existingPci))
        {
            actor.SetPersonalIdentity(existingPci);
            return;
        }

        // 先按宗法定入哪一族：在位君主、储君一方，宗室一方，华夏一系随父，其余婚姻为主的一方。
        // 以前先看原版分给孩子的氏族——原版常把孩子分在母亲的氏族，皇子就随母姓、入了母亲那一族
        List<PersonalClanIdentity> recordedParents = RecordedParents(actor);
        PersonalClanIdentity clanParent = SurnameInheritanceSystem.ClanParent(recordedParents);
        if (clanParent?._specificClan != null)
        {
            clanParent._specificClan.addActor(actor);
            PersonalClanIdentity created = actor.GetPersonalIdentity();
            if (created != null)
            {
                LinkRecordedParents(actor, created);
                if (clanParent.sex != ActorSex.Male && clanParent._specificClan.Matrilineal()) created.matrilineal_birth = true;
                Actor parentActor = clanParent.is_alive && !clanParent.is_virtual ? clanParent._actor : null;
                SyncVanillaClan(actor);
                if (clanParent._specificClan.Patrilineal() || clanParent._specificClan.Matrilineal() ||
                    SurnameInheritanceSystem.Reigns(parentActor) || SurnameInheritanceSystem.Dynasty(clanParent) > 0)
                    SurnameInheritanceSystem.ApplySurname(created,
                        !string.IsNullOrWhiteSpace(clanParent.surname) ? clanParent.surname : clanParent._specificClan.name);
                return;
            }
        }

        SpecificClan actorClan = actor.clan?.GetSpecificClan();
        if (actorClan != null)
        {
            actorClan.addActor(actor);
            // 父母(含已故、已转为虚拟族人的)都接上，不只认在世的实体父母
            LinkRecordedParents(actor, actor.GetPersonalIdentity());
            return;
        }

        PersonalClanIdentity parentIdentity = RecordedParents(actor).Find(identity => identity.is_main);
        if (parentIdentity?._specificClan != null)
        {
            parentIdentity._specificClan.addActor(actor);
            LinkRecordedParents(actor, actor.GetPersonalIdentity());
            if (actor.GetPersonalIdentity() != null) return;
        }

        newSpecificClan(actor, show_log);
    }

    // "是不是同一家"：同一个宗族，或者同出一个始祖宗族的分支(别子为祖的王子、迁居他乡的一支仍是宗室)。
    // 两边都为空时跟原来的 == 一样算相同。
    // 同一世系的所有宗族(始祖宗族和它分出的各支，含本宗)
    public static List<SpecificClan> LineageClans(SpecificClan clan)
    {
        if (clan == null) return new List<SpecificClan>();
        lock (_clansLock)
        {
            SyncLineages();
            SpecificClan root = clan.GetRootClan();
            var result = _lineages.TryGetValue(root, out List<SpecificClan> members)
                ? new List<SpecificClan>(members) : new List<SpecificClan>();
            if (CacheAudit.Sampled(16))
                CacheAudit.Compare("世系索引", result.SequenceEqual(_specificClans.Where(other =>
                    other != null && (other == clan || other.GetRootClan() == root))));
            if (!result.Contains(clan)) result.Add(clan);
            return result;
        }
    }

    // 世系索引：始祖宗族 → 同一世系的各支(先后同宗族列表)。以前找一次本家要把所有宗族各问一遍始祖，
    // 后期四万个宗族的档一次五十到三百多毫秒，而选官、立储、选将、谋位都要找。一支从哪支分出来的立下就不改，
    // 只有增删要跟：新立的都加在末尾，补进去就行；删的几处见 DetachLineages
    private static readonly Dictionary<SpecificClan, List<SpecificClan>> _lineages = new();
    private static int _lineageCount = -1;
    private static List<SpecificClan> _lineageSource;

    private static void SyncLineages()
    {
        if (_lineageCount < 0 || !ReferenceEquals(_lineageSource, _specificClans) || _lineageCount > _specificClans.Count)
        {
            _lineages.Clear();
            _lineageSource = _specificClans;
            _lineageCount = 0;
        }
        for (; _lineageCount < _specificClans.Count; _lineageCount++)
            if (_specificClans[_lineageCount] is SpecificClan clan) AttachLineage(clan);
    }

    private static void AttachLineage(SpecificClan clan)
    {
        SpecificClan root = clan.parent_clan_id < 0 ? clan : clan.GetRootClan();
        if (!_lineages.TryGetValue(root, out List<SpecificClan> members)) _lineages[root] = members = new List<SpecificClan>(1);
        members.Add(clan);
    }

    // 要删这些宗族(还在列表里时调)：先把它们所在的世系整个取下，返回剩下的各支；删完交 ReattachLineages 另认始祖
    // (删的是始祖、中间一支时，下面的支脉从此各成一家)。索引还没建、换了列表的返回空，下回用时整本重编
    private static List<SpecificClan> DetachLineages(Func<SpecificClan, bool> doomed)
    {
        if (_lineageCount < 0 || !ReferenceEquals(_lineageSource, _specificClans)) return null;
        SyncLineages();
        var left = new List<SpecificClan>();
        foreach (SpecificClan clan in _specificClans)
        {
            if (clan == null || !doomed(clan)) continue;
            SpecificClan root = clan.GetRootClan();
            if (!_lineages.TryGetValue(root, out List<SpecificClan> members)) continue;
            _lineages.Remove(root);
            foreach (SpecificClan member in members)
                if (!doomed(member)) left.Add(member);
        }
        return left;
    }

    private static void ReattachLineages(List<SpecificClan> left)
    {
        _lineageCount = left == null ? -1 : _specificClans.Count;
        if (left != null)
            foreach (SpecificClan clan in left) AttachLineage(clan);
    }

    public static bool SameLineage(SpecificClan a, SpecificClan b)
    {
        if (a == b) return true;
        if (a == null || b == null) return false;
        if (a.parent_clan_id < 0 && b.parent_clan_id < 0) return false;
        return a.GetRootClan() == b.GetRootClan();
    }

    // 按 id 找宗族：以前每次都在整个宗族列表里线性查找(几万个宗族时，每个族人取一次宗族就要扫几万遍，
    // 分户、族长、宗族分支这些逐人处理的地方因此每帧卡十几毫秒)。改用字典索引；列表的增删有好几处
    // 直接改 _specificClans，索引在数量变化或查到的对不上时整体重建
    private static readonly Dictionary<long, SpecificClan> _clanIndex = new();
    private static int _clanIndexCount = -1;
    private static List<SpecificClan> _clanIndexList;

    public static SpecificClan Get(long id)
    {
        lock (_clansLock)
        {
            if (_clanIndexCount != _specificClans.Count || !ReferenceEquals(_clanIndexList, _specificClans))
            {
                // 只是多了几个(新立的宗族都加在末尾)：把末尾这几个补进索引，不整本重编。
                // 删的那几处都跟着改索引或把它作废(_clanIndexCount = -1)，所以个数变多只会是末尾新加的
                int added = _specificClans.Count - _clanIndexCount;
                if (ReferenceEquals(_clanIndexList, _specificClans) && added > 0 && _clanIndexCount >= 0)
                {
                    for (int i = _clanIndexCount; i < _specificClans.Count; i++)
                        if (_specificClans[i] != null) _clanIndex[_specificClans[i].id] = _specificClans[i];
                    _clanIndexCount = _specificClans.Count;
                }
                else RebuildClanIndex();
            }
            if (CacheAudit.Sampled(64))
            {
                // 核对(见 CacheAudit)：索引答的同把列表从头找一遍(头一个同 id 的；同 id 有两个时索引记的是后一个，算对得上)一样
                _clanIndex.TryGetValue(id, out SpecificClan indexed);
                SpecificClan scanned = _specificClans.FindLast(other => other != null && other.id == id);
                CacheAudit.Compare("宗族索引", ReferenceEquals(indexed != null && indexed.id == id ? indexed : null, scanned) ||
                                             indexed != null && indexed.id != id);
            }
            if (!_clanIndex.TryGetValue(id, out SpecificClan clan)) return null;
            if (clan != null && clan.id == id) return clan;
            // 索引过期(宗族改过 id 或被原地替换)：重建一次再查
            RebuildClanIndex();
            return _clanIndex.TryGetValue(id, out clan) ? clan : null;
        }
    }

    private static void RebuildClanIndex()
    {
        _clanIndex.Clear();
        foreach (SpecificClan clan in _specificClans)
            if (clan != null) _clanIndex[clan.id] = clan;
        _clanIndexCount = _specificClans.Count;
        _clanIndexList = _specificClans;
    }
    public static void Remove(SpecificClan sc)
    {
        lock (_clansLock)
        {
            // 只删头一个同 id 的(与以前一样)；可能还有同 id 的留着，索引作废、下回查时整本重编
            int at = _specificClans.FindIndex(other => other != null && other.id == sc.id);
            if (at < 0) return;
            SpecificClan gone = _specificClans[at];
            List<SpecificClan> kin = DetachLineages(c => c == gone);
            _specificClans.RemoveAt(at);
            _clanIndexCount = -1;
            ReattachLineages(kin);
        }
    }
}

public class PersonalClanIdentity
{
    private const string UnresolvedChildNameMarker = "§";
    public long id { get; set; }
    public long specific_clan_id { get; set; }
    public long actor_id { get; set; }
    // 生于母系氏族阶段、随母入氏(见 PrehistoricClanSystem)：读档的父系修正不把他挪回父亲那一族
    public bool matrilineal_birth;
    public string merit = "";
    public string honoraryOfficial = "";
    public string PeeragesLevel = "";
    public string officialLevel = "";
    public string kingdomName = "";
    public string cityName = "";
    public string educationLevel = "";
    public string culture = "";
    public string officeName = "";
    public string fullOfficeName = "";
    // 封国国君身后的谥号(湘文侯)，见 FeudalPosthumousSystem
    public string posthumous_name = "";
    // 受封过的王号(藩王，如"湘王")：人没了、转为虚拟族人后也留着，宗室入继按它找藩王一系(见 PrinceLineage)
    public string prince_title = "";
    // 直接封给本人的虚封爵号("冠军侯"、"赵王")与等级，见 DirectPeerage：一家的宗子封在世爵上(GentrySystem.Decree)，其余的记在这里
    public string granted_title = "";
    public int granted_level = -1;
    // 封号认的王国法理、封他的帝国；身后已经传下去(或无人可传)的记 granted_passed
    public long granted_title_id = -1L;
    public long granted_empire_id = -1L;
    public bool granted_passed;
    // 公主封号用的地名("某某公主"里的某某，见 PrinceLineage.GrantPrincesses)：出嫁、父亲身故后也留着
    public string princess_place = "";
    public string clanName = "";
    public string familyName = "";
    public string factionName = "";
    public List<string> ownedTitleNames = new List<string>();
    public string name { get; set; }
    [JsonIgnore]
    public SpecificClan _specificClan => SpecificClanManager.Get(specific_clan_id);
    public ActorSex sex { get; set; }
    public int recordedAge { get; set; } = -1;
    public string birthday { get; set; }
    public string deathday { get; set; }
    public string species { get; set; }
    [JsonIgnore]
    public Actor _actor => World.world.units.get(actor_id);
    public int rank = 1;
    private bool _isAlive;
    public bool is_alive
    {
        get => _isAlive;
        set { if (_isAlive == value) return; _isAlive = value; _specificClan?.InvalidatePeople(); }
    }
    public bool is_concubine {  get; set; } = false; //是否是小妾/男宠（当小妾/男宠无自身宗族时，会加入丈夫/妻子氏族并标记为小妾/男宠身份）
    public bool is_main { get; set; } = true; //在婚姻关系中是否为主要角色（对于爱人来说是嫁/入赘，还是娶/招亲）
    [JsonIgnore]
    public int age
    {
        get
        {
            Actor actor = _actor;
            if (is_alive && actor != null) return actor.getAge();
            // 记着出生时刻的按出生时刻算(并回、落成来回不再丢不满一年的零头，见 birth_time)
            if (is_alive && is_virtual && birth_time >= 0d && World.world != null)
                return Math.Max(0, Date.getYearsSince(birth_time));
            if (is_alive && is_virtual && virtual_since >= 0d && World.world != null)
                return recordedAge + Date.getYearsSince(virtual_since);
            return recordedAge;
        }
    }
    [JsonIgnore] public string isMainText => hasLover()?(is_main ? "i_first" : "i_second"):"i_none_lover";
    public int generation { get; set; }
    public long mother { get; set; } = -1L; //母亲
    public long father { get; set; } = -1L; //父亲
    public long father_in_law { get; set; } = -1L; //义父
    public long mother_in_law { get; set; } = -1L; //义母
    public (long specific_clan, long identity) lover = (-1L, -1L); //正妻/正夫
    public List<(long specific_clan, long identity)> concubines = new(); //小妾/情人
    public List<long> children = new List<long>();
    public List<CrimeRecord> crime_records = new List<CrimeRecord>();
    // 前科(已判的案，与未发的 crime_records 分开；至多 8 条)与在押(刑期，刑满或大赦释放)，见 EmpireLawSystem.Records
    public List<LawConvictionRecord> law_convictions;
    public LawImprisonment law_imprisonment;
    public bool ShouldSerializelaw_convictions() => law_convictions != null && law_convictions.Count > 0;
    public bool ShouldSerializelaw_imprisonment() => law_imprisonment != null;
    // 起兵叛乱、拥兵自立的次数(量刑天平的叛逆砝码，见 SentencingScale；LawEvents.TrackRebelLeader 记)
    public int law_rebellions;
    public int law_secessions;
    public bool ShouldSerializelaw_rebellions() => law_rebellions > 0;
    public bool ShouldSerializelaw_secessions() => law_secessions > 0;
    // 败将问责(见 WarHonors)：夺职后到这个世界时间之前不再起用为统领、主将，-1 = 没有；准他戴罪立功时记着的过
    public double command_barred_until = -1d;
    public float war_guilt;
    public bool ShouldSerializecommand_barred_until() => command_barred_until >= 0d;
    public bool ShouldSerializewar_guilt() => war_guilt > 0f;
    // 宗人府议处(见 EmpireLawSystem.ApplyRoyalCourt)：废储(不再入继承人之列)；废为庶人(不再算宗室)
    public bool disinherited;
    public bool stripped_royal;
    public bool ShouldSerializedisinherited() => disinherited;
    // 出身(见 WedlockSystem)：私生的(连同后人)同时记 disinherited，准正后去掉；前妻判了婚姻无效入修道院，不再嫁
    public const int Lawful = 0, NaturalBorn = 1, Legitimated = 2;
    public int birth_status;
    public bool cloistered;
    [JsonIgnore] public bool Natural => birth_status == NaturalBorn;
    public bool ShouldSerializebirth_status() => birth_status != Lawful;
    public bool ShouldSerializecloistered() => cloistered;
    // 被俘待赎，关在哪国(见 ChivalrySystem)
    public long captive_of = -1L;
    public bool ShouldSerializecaptive_of() => captive_of >= 0L;
    // 丁忧守制到何时(世界时间，见 QingyiSystem)：守制期间不出仕
    public double mourning_until = -1d;
    public bool ShouldSerializemourning_until() => mourning_until > 0d;
    // 致仕在籍(起复之前不再出仕，见 QingyiSystem.Elders)
    public bool retired;
    public bool ShouldSerializeretired() => retired;
    // 禁锢(本人与子孙不得出仕)：记在族谱上，人被并回人口、再落成都还在，子孙按族谱的父母往上查(见 OfficeBans)
    public List<long> banned_office_empires { get; set; }
    public List<long> banned_office_kingdoms { get; set; }
    public bool ShouldSerializebanned_office_empires() => banned_office_empires?.Count > 0;
    public bool ShouldSerializebanned_office_kingdoms() => banned_office_kingdoms?.Count > 0;
    public bool ShouldSerializestripped_royal() => stripped_royal;
    // 神力加在量刑天平上的砝码与保释(见 EmpireLawSystem.Divine(用户 2026-11-10 "量刑玩家也要能添加，比如添加罪名、添加保释条件什么的"))
    public List<LawCustomWeight> law_custom_weights;
    public LawBail law_bail;
    public bool ShouldSerializelaw_custom_weights() => law_custom_weights != null && law_custom_weights.Count > 0;
    public bool ShouldSerializelaw_bail() => law_bail != null;
    [JsonConverter(typeof(PersonalHistoryListConverter))]
    public List<PersonalHistoryRecord> personal_history = new List<PersonalHistoryRecord>();
    // 个人恩怨(恩主、门生、宿敌，至多三条，见 PersonalTieSystem)
    public List<PersonalTie> ties { get; set; }
    public bool ShouldSerializeties() => ties != null && ties.Count > 0;
    // 志向(封侯、拜相、敛财、扬名、篡位，见 AmbitionSystem)与是否已达成
    public string ambition { get; set; } = "";
    public bool ambition_done { get; set; }
    public bool ShouldSerializeambition() => !string.IsNullOrEmpty(ambition);
    public bool ShouldSerializeambition_done() => ambition_done;
    [JsonIgnore]
    public List<PersonalHistoryRecord> related_history_records = new List<PersonalHistoryRecord>();
    public List<long> pending_child_birth_history_parents = new List<long>();
    public bool death_history_recorded = false;

    // —— 虚拟族谱(无小人模式，见 VirtualGenealogySystem) ——
    // 并入人口数据后没有实体单位、但仍在世的族人：只记人名、出生地、受封(爵位/封号)，需要时再落成实体
    public bool is_virtual { get; set; }
    // Personal name parts survive virtualisation; familyName below is a household label.
    public string given_name { get; set; } = "";
    public string surname { get; set; } = "";
    // 手改过名字、连姓也改了(见 PersonRename)：起名修复、按本族统一姓氏时不改回去
    public bool custom_name, custom_surname;
    public bool ShouldSerializecustom_name() => custom_name;
    public bool ShouldSerializecustom_surname() => custom_surname;
    public string birthplace { get; set; } = "";
    // 落成实体时生成在哪座城(并入时所在的城)
    public long virtual_city_id { get; set; } = -1L;
    // 成为虚拟族人的时间，用来推算年龄
    public double virtual_since { get; set; } = -1d;
    // 出生时刻(世界时间，同原版 created_time 减去额外年龄，见 ActorExtension.TrueBirthTime)：记着的按它算年龄，
    // 并回人口、落成实体来回不丢零头(2026-12-02 朝堂人物纯数据化 7.3)；-1 为不知道(旧档、旧写法)，照 recordedAge + 虚拟以来的整年数
    public double birth_time { get; set; } = -1d;
    // 真实年龄的天年锚定(见 RealisticAgeSystem.RoyalLifespan；2026-12-02 起记在族谱身份上，并回人口、落成都跟人走，不为它建扩展数据)：
    // 成为君主、储君时的年纪与保底到几岁；上回查老死时是哪国的君主储君(-1 上回不在位，-2 剧本开局记下、还没查过)；
    // 剧本开局保底到几岁(还在君位储位就照它)。-1 为没有
    public int royal_anchor_age { get; set; } = -1;
    public int royal_anchor_floor { get; set; } = -1;
    public long royal_anchor_realm { get; set; } = -1L;
    public int royal_scenario_floor { get; set; } = -1;
    // 名望年入上回记在哪一年、那一年记了多少(见 RenownSystem)：同一人一年只记一回，实体生日只补差额；-1 为没记过
    public int renown_year { get; set; } = -1;
    public int renown_year_income { get; set; }
    // 关着真实年龄时上回掷老死是哪一年(见 RealisticAgeSystem.NativeDue)：族谱年度身故一轮跨了几年的按年数复合；-1 为没掷过
    public int native_death_year { get; set; } = -1;
    // 旧档字段：以前真实年龄的预定寿数(60~80)；现在天年按科技时代现算(见 RealisticAgeSystem.NaturalDeathAge)，不再读写
    public int virtual_death_age { get; set; } = -1;
    // 并回人口时的名望：落成时照每年去一成折算回来(见 RenownSystem.Decay)，以前落成回来名望一律从零起，
    // 外戚首领、宗亲这些要看名望的人一转虚拟就永远够不上门槛
    public int virtual_renown { get; set; }
    // 地图上没有实体的人上次添丁的时间(虚拟储君、虚拟妃嫔按族谱生育，见 RoyalHouseSystem)：一年半一胎照算，
    // 落成时接到单位的 last_royal_birth，转虚拟时从单位接过来
    public double virtual_last_birth { get; set; } = -1d;
    // Native lifespan and immortality survive conversion; null is a legacy save.
    public float? virtual_native_lifespan { get; set; }
    public bool virtual_immortal { get; set; }
    // 已存在的个人钱包保管额；落成、继承不作为当期收入，旧档缺省为空。
    public WalletReserve wallet_reserve { get; set; }
    // Newtonsoft convention: do not inflate every historical person with an empty account.
    public bool ShouldSerializewallet_reserve() => wallet_reserve != null &&
        (wallet_reserve.cash != 0L || wallet_reserve.loot != 0L);

    // 存档时省略仍是初始值的字段(读档按初始值还原；用户 2026-10-27 存档 154MB、族谱 4.5 万人，这一项约省 30MB)
    private static bool Set(string value) => !string.IsNullOrEmpty(value);
    private static bool Any<T>(List<T> list) => list != null && list.Count > 0;
    public bool ShouldSerializemerit() => Set(merit);
    public bool ShouldSerializehonoraryOfficial() => Set(honoraryOfficial);
    public bool ShouldSerializePeeragesLevel() => Set(PeeragesLevel);
    public bool ShouldSerializeofficialLevel() => Set(officialLevel);
    public bool ShouldSerializekingdomName() => Set(kingdomName);
    public bool ShouldSerializecityName() => Set(cityName);
    public bool ShouldSerializeeducationLevel() => Set(educationLevel);
    public bool ShouldSerializeofficeName() => Set(officeName);
    public bool ShouldSerializefullOfficeName() => Set(fullOfficeName);
    public bool ShouldSerializeposthumous_name() => Set(posthumous_name);
    public bool ShouldSerializeprince_title() => Set(prince_title);
    public bool ShouldSerializegranted_title() => Set(granted_title);
    public bool ShouldSerializegranted_level() => granted_level >= 0;
    public bool ShouldSerializegranted_title_id() => granted_title_id >= 0;
    public bool ShouldSerializegranted_empire_id() => granted_empire_id >= 0;
    public bool ShouldSerializegranted_passed() => granted_passed;
    public bool ShouldSerializeprincess_place() => Set(princess_place);
    public bool ShouldSerializeclanName() => Set(clanName);
    public bool ShouldSerializefamilyName() => Set(familyName);
    public bool ShouldSerializefactionName() => Set(factionName);
    public bool ShouldSerializegiven_name() => Set(given_name);
    public bool ShouldSerializesurname() => Set(surname);
    public bool ShouldSerializebirthplace() => Set(birthplace);
    public bool ShouldSerializeownedTitleNames() => Any(ownedTitleNames);
    public bool ShouldSerializeconcubines() => Any(concubines);
    public bool ShouldSerializechildren() => Any(children);
    public bool ShouldSerializecrime_records() => Any(crime_records);
    public bool ShouldSerializepersonal_history() => Any(personal_history);
    public bool ShouldSerializepending_child_birth_history_parents() => Any(pending_child_birth_history_parents);
    public bool ShouldSerializematrilineal_birth() => matrilineal_birth;
    public bool ShouldSerializeis_concubine() => is_concubine;
    public bool ShouldSerializeis_main() => !is_main;
    public bool ShouldSerializedeath_history_recorded() => death_history_recorded;
    public bool ShouldSerializeis_virtual() => is_virtual;
    public bool ShouldSerializevirtual_immortal() => virtual_immortal;
    public bool ShouldSerializerank() => rank != 1;
    public bool ShouldSerializerecordedAge() => recordedAge != -1;
    public bool ShouldSerializegeneration() => generation != 0;
    public bool ShouldSerializefather() => father != -1L;
    public bool ShouldSerializemother() => mother != -1L;
    public bool ShouldSerializefather_in_law() => father_in_law != -1L;
    public bool ShouldSerializemother_in_law() => mother_in_law != -1L;
    public bool ShouldSerializelover() => lover.specific_clan != -1L || lover.identity != -1L;
    public bool ShouldSerializevirtual_city_id() => virtual_city_id != -1L;
    public bool ShouldSerializevirtual_since() => virtual_since != -1d;
    public bool ShouldSerializevirtual_death_age() => virtual_death_age != -1;
    public bool ShouldSerializevirtual_renown() => virtual_renown > 0;
    public bool ShouldSerializevirtual_last_birth() => virtual_last_birth >= 0d;
    public bool ShouldSerializevirtual_native_lifespan() => virtual_native_lifespan.HasValue;
    public bool ShouldSerializebirth_time() => is_alive && birth_time >= 0d;
    public bool ShouldSerializeroyal_anchor_age() => is_alive && royal_anchor_age >= 0;
    public bool ShouldSerializeroyal_anchor_floor() => is_alive && royal_anchor_age >= 0;
    public bool ShouldSerializeroyal_anchor_realm() => is_alive && royal_anchor_age >= 0 && royal_anchor_realm != -1L;
    public bool ShouldSerializeroyal_scenario_floor() => is_alive && royal_scenario_floor >= 0;
    public bool ShouldSerializerenown_year() => is_alive && renown_year >= 0;
    public bool ShouldSerializerenown_year_income() => is_alive && renown_year >= 0 && renown_year_income != 0;
    public bool ShouldSerializenative_death_year() => is_alive && native_death_year >= 0;

    // 需要这个人(继承、分封、作乱……)时调用：虚拟族人当场落成实体，否则返回现有实体
    public Actor Realize() => is_alive ? VirtualGenealogySystem.Realize(this) : _actor;

    public void newPersonalClanIdentity(SpecificClan specificClan, Actor a)
    {
        id = IdGenerator.NextId();
        is_alive = true;
        actor_id = a.getID();
        specific_clan_id = specificClan.id;
        name = a.getName();
        given_name = a.GetModName()?.firstName ?? "";
        surname = a.GetModName()?.familyName ?? "";
        birthday = a.TrueBirthday();
        sex = a.data.sex;
        recordedAge = a.getAge();
        species = a.asset.id;
        is_main = true;
        culture = CultureService.ResolveRecordedActorCulture(a);
        generation = 0;
    }

    public void SetOfficeName(string name)
    {
        this.officeName = name;
    }
    public void recordAllInfo()
    {
        Actor actor = _actor;
        if (actor == null) return;
        given_name = actor.GetModName()?.firstName ?? given_name;
        surname = actor.GetModName()?.familyName ?? surname;
        culture = CultureService.ResolveRecordedActorCulture(actor, culture);
        recordedAge = actor.getAge();
        OfficeIdentity identity = null;
        if (actor.hasCity())
        {
            identity = actor.GetIdentity(); 
        }
        kingdomName = actor.kingdom.name;
        cityName = actor.hasCity()?actor.city.name:"";
        if (identity!=null)
        {
            merit = string.Join("_", culture, "meritlevel", identity.peerageType.ToString(), identity.meritLevel);
            honoraryOfficial = OfficialRankSystem.Of(actor).Key ??
                               string.Join("_", culture, "honoraryofficial", identity.peerageType.ToString(), identity.honoraryOfficial);
            officialLevel = DynastyNaming.RankKey(actor.kingdom.GetRegime().type, identity.officialLevel,
                CityLeaders.CityOf(actor) is { } seat ? seat : actor.kingdom);
        }
        if (actor.GetOffice() != null)
        {
            officeName = actor.GetOffice().GetOfficeName();
            fullOfficeName = actor.GetOffice().GetName(actor.GetOffice().meta_object);
        }
        clanName = actor.hasClan() ? actor.clan.data.name : "";
        familyName = actor.hasFamily() ? actor.family.data.name : "";
        factionName = actor.GetFaction()?.Name ?? "";
        ownedTitleNames = (actor.GetOwnedTitle() ?? new List<long>())
            .Select(titleId => ModClass.KINGDOM_TITLE_MANAGER.get(titleId)?.data?.name)
            .Where(titleName => !string.IsNullOrWhiteSpace(titleName))
            .Distinct()
            .ToList();
        educationLevel = (actor.hasTrait("jingshi") ? "trait_jingshi" : "") +"/" +(actor.hasTrait("gongshi") ? "trait_gongshi" : "") +"/"+ (actor.hasTrait("juren")?"trait_juren":"");
        PeeragesLevel = string.Join("_", culture, actor.GetPeeragesLevel().ToString());
    }
    public bool isMale()
    {
        return sex == ActorSex.Male;
    }

    public bool hasLover()
    {
        return lover != (-1L, -1L);
    }

    // 能否与 partnerId 结为夫妻/纳为妾：没有配偶，或配偶已去世(丧偶)，或本来就是这个人
    public bool IsFreeToMarry(long partnerId)
    {
        if (cloistered) return false;
        if (!hasLover() || lover.identity == partnerId) return true;
        PersonalClanIdentity current = SpecificClanManager.getPerson(lover.identity);
        return current == null || !current.is_alive;
    }

    public string getDeathday()
    {
        if ( String.IsNullOrEmpty(deathday))
        {
            return LM.Get("until_now");
        }
        return deathday;
    }
    
    public bool IsHeirPriority()
    {
        return (_specificClan.isMalePriority() && this.sex == ActorSex.Male) || (!_specificClan.isMalePriority() && this.sex == ActorSex.Female);
    }

    public bool CanHeir(PersonalClanIdentity identity=null)
    {
        return is_main&&IsHeirPriority()&&is_alive&&identity?.id!=id&&!disinherited;
    }

    public void setLover(Actor actor, bool isCus = false, bool recordHistory = true)
    {
        if (actor == null) return;
        if (!isCus)
        {
            if (this.lover!= (-1L, -1L)) return;
        }
        actor.CheckSpecificClan(false);
        PersonalClanIdentity lpci = actor.GetPersonalIdentity();
        if (lpci == null || lpci.id == id) return;
        // 妾室须是异性
        if (isCus && lpci.sex == sex) return;
        // 对方已有在世的配偶、或已是别人的妾：不能再嫁娶(以前直接覆盖对方的配偶记录，
        // 原配偶那边还指着他，于是双方的配偶名字对不上)。丧偶的可以再婚
        if (!lpci.IsFreeToMarry(id)) return;
        lpci.lover.specific_clan = specific_clan_id;
        lpci.lover.identity = id;
        // 谁为主(娶、招亲)：按宗族男女优先；在位的君主、储君成婚，君主一方为主(配偶嫁入或入赘皇族)，
        // 女主大婚时子女随君主姓、入皇族宗族，帝系不断(见 SurnameInheritanceSystem.Reigns)
        bool selfMain = IsHeirPriority();
        bool selfReigns = SurnameInheritanceSystem.Reigns(_actor), otherReigns = SurnameInheritanceSystem.Reigns(actor);
        if (selfReigns != otherReigns) selfMain = selfReigns;
        lpci.is_main = !selfMain;
        if (!isCus)
        {
            lover.specific_clan = lpci.specific_clan_id;
            lover.identity = lpci.id;
            is_main = selfMain;
            if (recordHistory)
            {
                string partnerName = actor.getName();
                if (string.IsNullOrWhiteSpace(partnerName)) partnerName = lpci.name;
                string selfName = _actor?.getName();
                if (string.IsNullOrWhiteSpace(selfName)) selfName = name;
                _actor?.RecordPersonalHistory(string.Format(LM.Get("personal_history_married"), partnerName),
                    "personal_history_married", actor.id, lpci.id);
                actor.RecordPersonalHistory(string.Format(LM.Get("personal_history_married"), selfName),
                    "personal_history_married", _actor?.id ?? -1L, id);
            }
        }
        else
        {
            if (!concubines.Contains((lpci._specificClan.id, lpci.id)))
            {
                _actor.RecordAddLoverTime();
                lpci.is_main = false;
                is_main = true;
                lpci.is_concubine = true;
                concubines.Add((lpci._specificClan.id, lpci.id));
                if (recordHistory)
                {
                    string concubineName = actor.getName();
                    if (string.IsNullOrWhiteSpace(concubineName)) concubineName = lpci.name;
                    string selfName = _actor?.getName();
                    if (string.IsNullOrWhiteSpace(selfName)) selfName = name;
                    _actor?.RecordPersonalHistory(string.Format(LM.Get("personal_history_took_concubine"), concubineName),
                        "personal_history_took_concubine", actor.id, lpci.id);
                    actor.RecordPersonalHistory(string.Format(LM.Get("personal_history_became_concubine"), selfName),
                        "personal_history_became_concubine", _actor?.id ?? -1L, id);
                }
            }
        }
    }

    public void setParent(PersonalClanIdentity identity, bool recordHistory = true)
    {
        if (identity==null) return;
        if (identity.sex==ActorSex.Male)
        {
            father = identity.id;
        } else
        {
            mother = identity.id;
        }

        bool addedChild = !identity.children.Contains(this.id);
        if (addedChild)
        {
            identity.children.Add(this.id);
            rank = identity.children.Count;
            if (recordHistory)
            {
                string childName = _actor?.GetModName()?.has_whole_name(_actor) == true
                    ? _actor.getName()
                    : UnresolvedChildNameMarker;
                // 父母是虚拟族人的也记(以前只记在地图上的父母，见 PersonView)
                PersonView parent = PersonView.Of(identity);
                if (parent.Alive)
                    parent.Note(string.Format(LM.Get("personal_history_child_born"), childName),
                        "personal_history_child_born", _actor?.id ?? -1L, id);
            }
        }

        // 父辈是虚拟族人(族谱里有、地图上没有人物)时 identity._actor 为空：不能照它的宗族改，
        // 以前在这里抛空引用，日志报"继承帝国信息失败"(独立游戏移植时发现)
        if (identity.is_main&&identity.is_alive&&identity._actor!=null&&_actor!=null)
        {
            _actor.setClan(identity._actor.clan);
        }

        sex = _actor.data.sex;
        generation = identity.generation + 1;
    }

    public void RecordPendingChildBirthHistory()
    {
        if (pending_child_birth_history_parents == null || pending_child_birth_history_parents.Count == 0) return;
        if (_actor?.GetModName()?.has_whole_name(_actor) != true) return;
        string childName = _actor.getName();

        name = childName;
        foreach (long parentId in pending_child_birth_history_parents.ToList())
        {
            PersonView parent = PersonView.Of(SpecificClanManager.getPerson(parentId));
            if (parent.Alive)
                parent.Note(string.Format(LM.Get("personal_history_child_born"), childName), "personal_history_child_born",
                    _actor?.id ?? -1L, id);
        }
        pending_child_birth_history_parents.Clear();
    }

    public void AddRelatedHistoryRecord(PersonalHistoryRecord record)
    {
        if (record == null) return;
        related_history_records ??= new List<PersonalHistoryRecord>();
        if (!related_history_records.Contains(record))
        {
            related_history_records.Add(record);
        }
    }

    public void BackfillRelatedHistoryRecords()
    {
        Actor actor = _actor;
        if (actor == null || actor.GetModName()?.has_whole_name(actor) != true) return;
        string fullName = actor.getName();
        if (string.IsNullOrWhiteSpace(fullName)) return;

        foreach (PersonalHistoryRecord record in related_history_records ?? new List<PersonalHistoryRecord>())
        {
            if (record?.event_key == "personal_history_child_born" &&
                record.content?.Contains(UnresolvedChildNameMarker) == true)
            {
                record.content = string.Format(LM.Get(record.event_key), fullName);
            }
        }
    }

    public void BackfillCurrentEraNameHistory()
    {
        Actor actor = _actor;
        Empire empire = actor?.GetEmpire();
        if (actor == null || empire == null || !KingdomRulers.IsRulerOf(PersonView.Of(actor), empire.CoreKingdom) || !empire.HasYearName() ||
            empire.data.newEmperor_timestamp < 0) return;

        string content = string.Format(LM.Get("personal_history_new_year_name"), empire.data.year_name);
        if (personal_history?.Any(record => record?.content == content) == true) return;

        personal_history ??= new List<PersonalHistoryRecord>();
        personal_history.Add(new PersonalHistoryRecord
        {
            timestamp = empire.YearNameSince,
            date = empire.data.year_name + "\u200A1" + LM.Get("Year"),
            content = content,
            kingdom_name = actor.kingdom?.GetKingdomName() ?? "",
            empire_id = empire.id,
            event_key = "personal_history_new_year_name",
            owner_personal_identity_id = id
        });
    }

    public void BackfillChildBirthHistoryNames()
    {
        if (personal_history == null || children == null || children.Count == 0) return;
        var namedChildren = children
            .Select(SpecificClanManager.getPerson)
            .Where(child => child != null && !string.IsNullOrWhiteSpace(GetChildName(child)))
            .ToList();
        if (namedChildren.Count == 0) return;

        var recordsByDay = personal_history
            .Where(IsUnnamedChildBirthRecord)
            .GroupBy(record => GetHistoryDay(record.timestamp));
        foreach (var recordGroup in recordsByDay)
        {
            List<PersonalClanIdentity> candidates = namedChildren
                .Where(child => GetHistoryDay(child.birthday) == recordGroup.Key)
                .ToList();
            if (candidates.Count == 0) continue;

            var assignedChildren = new HashSet<long>();
            foreach (PersonalHistoryRecord knownRecord in personal_history.Where(record => GetHistoryDay(record.timestamp) == recordGroup.Key))
            {
                foreach (PersonalClanIdentity child in candidates)
                {
                    string childName = GetChildName(child);
                    if (IsChildBirthRecord(knownRecord) && !IsUnnamedChildBirthRecord(knownRecord) &&
                        knownRecord.content?.Contains(childName) == true)
                    {
                        assignedChildren.Add(child.id);
                    }
                }
            }

            foreach (PersonalHistoryRecord record in recordGroup.OrderBy(record => record.timestamp))
            {
                PersonalClanIdentity child = candidates.FirstOrDefault(candidate => !assignedChildren.Contains(candidate.id));
                if (child == null) break;
                string childName = GetChildName(child);
                record.content = string.Format(LM.Get("personal_history_child_born"), childName);
                record.event_key = "personal_history_child_born";
                record.related_actor_id = child.actor_id;
                record.related_personal_identity_id = child.id;
                child.AddRelatedHistoryRecord(record);
                assignedChildren.Add(child.id);
            }
        }
    }

    private static bool IsUnnamedChildBirthRecord(PersonalHistoryRecord record)
    {
        if (record == null) return false;
        string emptyRecord = string.Format(LM.Get("personal_history_child_born"), "");
        return record.content == emptyRecord || record.content == "诞下子嗣。" || record.content == "誕下子嗣。" ||
               record.content?.Contains(UnresolvedChildNameMarker) == true;
    }

    private static bool IsChildBirthRecord(PersonalHistoryRecord record)
    {
        if (record?.content == null) return false;
        string template = LM.Get("personal_history_child_born");
        int placeholderIndex = template.IndexOf("{0}", StringComparison.Ordinal);
        string prefix = placeholderIndex >= 0 ? template.Substring(0, placeholderIndex) : template;
        return record.content.StartsWith(prefix, StringComparison.Ordinal) || record.content.StartsWith("诞下子嗣", StringComparison.Ordinal) ||
               record.content.StartsWith("誕下子嗣", StringComparison.Ordinal);
    }

    private static string GetChildName(PersonalClanIdentity child)
    {
        Actor actor = child?._actor;
        return actor?.GetModName()?.has_whole_name(actor) == true ? actor.getName() : "";
    }

    private static string GetHistoryDay(double timestamp)
    {
        return HistoryDateFormatter.GetMonthDay(timestamp);
    }

    private static string GetHistoryDay(string formattedDate)
    {
        return HistoryDateFormatter.GetMonthDay(-1, formattedDate);
    }

    public void addChild(Actor actor, bool isNeedSetParentBoth=true, bool recordHistory = true)
    {
        PersonalClanIdentity existingIdentity = actor.GetPersonalIdentity();
        bool isNewIdentity = existingIdentity == null;
        PersonalClanIdentity pci = existingIdentity ?? actor.InitialPersonalIdentity(_specificClan);

        if (isNeedSetParentBoth)
        {
            if (actor.getParents().Any())
            {
                foreach (var parent in actor.getParents().ToList())
                {
                    parent.CheckSpecificClan(false);
                    PersonalClanIdentity pIdentity = parent.GetPersonalIdentity();
                    pci.setParent(pIdentity, recordHistory);
                }
            }
            else
            {
                pci.setParent(this, recordHistory);
            }
        }
        else
        {
            pci.setParent(this, recordHistory);
        }
        pci.generation = this.generation + 1;
        _specificClan.addActor(actor);
        if (recordHistory && isNewIdentity)
        {
            actor.RecordPersonalHistory(LM.Get("personal_history_born"));
        }
        actor.kingdom?.StartToChooseHeir();
        actor.kingdom?.RemoveCalcHeirStatus();
    }
}

public class PersonalTie
{
    // 对方的族谱身份
    public long other { get; set; } = -1L;
    // 1 对方是我的恩主、2 对方是我的门生、3 宿敌(见 PersonalTieSystem)
    public int kind { get; set; }
    // 由来(tie_cause_ 后缀)
    public string cause { get; set; } = "";
    public double since { get; set; } = -1d;
}

public class PersonalHistoryRecord
{
    public double timestamp { get; set; } = -1L;
    public string date { get; set; } = "";
    public string content { get; set; } = "";
    public string kingdom_name { get; set; } = "";
    public long empire_id { get; set; } = -1L;
    public string event_key { get; set; } = "";
    public long related_actor_id { get; set; } = -1L;
    public long related_personal_identity_id { get; set; } = -1L;
    public long owner_personal_identity_id { get; set; } = -1L;
    // 大事(例行公事以外的，见 BiographySystem)：生平瘦身时优先留下，列传据此成文
    public bool major { get; set; }

    // 存档时省略仍是初始值的字段(读档按初始值还原)，族谱生平约小三成
    public bool ShouldSerializetimestamp() => timestamp != -1d;
    public bool ShouldSerializekingdom_name() => !string.IsNullOrEmpty(kingdom_name);
    public bool ShouldSerializeempire_id() => empire_id != -1L;
    public bool ShouldSerializeevent_key() => !string.IsNullOrEmpty(event_key);
    public bool ShouldSerializerelated_actor_id() => related_actor_id != -1L;
    public bool ShouldSerializerelated_personal_identity_id() => related_personal_identity_id != -1L;
    // 主人读档时按族谱重设(见 SpecificClanManager.RebuildCache)，不存
    public bool ShouldSerializeowner_personal_identity_id() => false;
    public bool ShouldSerializemajor() => major;
}

public class CrimeRecord
{
    public int law_type { get; set; }
    public long kingdom_id { get; set; } = -1L;
    public long empire_id { get; set; } = -1L;
    public double crime_timestamp { get; set; } = -1L;
    public string crime_date { get; set; } = "";
    public bool resolved { get; set; } = false;
    public bool discovered { get; set; } = false;
    public double discovered_timestamp { get; set; } = -1L;
    public string discovered_date { get; set; } = "";
    // 赃额：这桩未发之罪累计贪墨了多少(量刑天平的赃额砝码，见 EmpireLawSystem.RecordCrime)
    public int amount { get; set; }
    public bool ShouldSerializeamount() => amount > 0;
}
