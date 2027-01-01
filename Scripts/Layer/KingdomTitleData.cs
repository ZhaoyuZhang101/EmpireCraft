using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EmpireCraft.Scripts.Layer;
public class KingdomTitleJurisdictionRecord
{
    public long kingdom_id = -1L;
    public string kingdom_name = "";
    public string relation = "";
    public double start_time = -1L;
    public double end_time = -1L;
}

public class KingdomTitleData: MetaObjectData
{
    public int banner_background_id { get; set; }
    public int banner_icon_id { get; set; }
    public string founder_actor_name { get; set; }
    [DefaultValue(-1L)]
    public long founder_actor_id { get; set; } = -1L;
    public string founder_kingdom_name { get; set; }

    [DefaultValue(-1L)]
    public long founder_kingdom_id { get; set; } = -1L;
    public string original_actor_asset;
    public long title_capital = -1L;
    public bool is_allow_to_inherit = false;

    public double title_controlled_rate = 0.9;

    public long owner = -1L;
    // 主人的族谱身份(2026-12-02 头衔按人，见 TitleHolders)：主人并回人口没有实体了、再落成换了编号，都按它认
    public long owner_identity = -1L;
    public bool ShouldSerializeowner_identity() => owner_identity > 0;
    public string province_name { get; set; }
    // 州名(见 PrefectureNaming)：手填的；自动起的、照哪个首府城名起的(自动的为空＝用法理名)
    public string prefecture_name = "";
    public bool ShouldSerializeprefecture_name() => !string.IsNullOrEmpty(prefecture_name);
    public string prefecture_auto = "";
    public bool ShouldSerializeprefecture_auto() => !string.IsNullOrEmpty(prefecture_auto);
    public string prefecture_from = "";
    public bool ShouldSerializeprefecture_from() => !string.IsNullOrEmpty(prefecture_from);
    // 名字照地名起的(城名、当时所属行政区的名字)：王国照旧可以这么叫，称帝时不拿它当帝国号(见 RealmNamingSystem.PlaceTitle)
    public bool place_name;
    // 法理名合不合法理文化已经核对过(见 NameCultureRepair)：只核对一次，以后法理文化变了名字也不改
    public bool name_culture_checked;

    public List<long> cities;
    public List<string> history_emperrors;
    public List<KingdomTitleJurisdictionRecord> jurisdiction_history = new List<KingdomTitleJurisdictionRecord>();
    public long main_kingdom { get; set; } = -1L;
    // 年度扫描上次看到的所属帝国法理(看换没换，见 DeJureShareSystem)
    public long dejure_last_core = -1L;
    public bool ShouldSerializedejure_last_core() => dejure_last_core >= 0;

    // 法理亲疏：与编号更大的那些法理的同省之谊、手动固定的数(见 TitleAffinitySystem)
    public Dictionary<long, float> province_bonds;
    public bool ShouldSerializeprovince_bonds() => province_bonds is { Count: > 0 };
    public Dictionary<long, float> affinity_pins;
    public bool ShouldSerializeaffinity_pins() => affinity_pins is { Count: > 0 };
    // 法理重要度：做京师、国都攒下的底蕴，手动固定的数(见 TitleImportanceSystem)
    public float prestige;
    public bool ShouldSerializeprestige() => prestige > 0f;
    public float? importance_pin;
    public bool ShouldSerializeimportance_pin() => importance_pin != null;
    // 世界法则「法理亲疏固定」开着时停在的数
    public float? importance_frozen;
    public bool ShouldSerializeimportance_frozen() => importance_frozen != null;

    // 法理图层上手动定的颜色(DeJureMap 调色板里第几色)；-1 自动着色
    public int map_color = -1;
    public bool ShouldSerializemap_color() => map_color >= 0;

    // 宣称账本：手添、手否的宣称(见 TitleClaims)
    public List<EmpireCraft.Scripts.GeneralSystems.TitleClaim> claims;
    public bool ShouldSerializeclaims() => claims is { Count: > 0 };

    public double timestamp_been_controlled;

    public double timestamp_established_time;

    // EmpireCraft culture key (for example Huaxia), not a vanilla species or Culture id.
    public string culture = "";
    // 初始文化(见 CultureService.GetInitialTitleCulture)：法理头衔最早的文化，供一键恢复；法理窗口里可以改
    public string initial_culture = "";
    public bool culture_explicit = false;
    public bool culture_locked = false;
    public double last_culture_check_timestamp = -1L;

    // 每种文化在这个法理头衔/省份上出现过的名字：key 是文化 key。一旦某个文化记录过名字就
    // 永久保留，只有玩家在法理界面手动删除才会清除，不会被文化转变逻辑自动覆盖或清空
    // （见 CultureService.ResolveCulturalTitleName）。
    public Dictionary<string, string> title_name_history = new Dictionary<string, string>();
    public Dictionary<string, string> province_name_history = new Dictionary<string, string>();
    // 剧本写好的各文化名已经记上(见 CultureNames；旧存档补过也算)，不再补
    public bool names_seeded = false;
    public bool ShouldSerializenames_seeded() => names_seeded;
    // 印度化而不在印度本土的地(东南亚)：种姓松，不受诸邦分裂那一套管(见 CasteSystem.Outer)
    public bool caste_outer = false;
    public bool ShouldSerializecaste_outer() => caste_outer;
}
