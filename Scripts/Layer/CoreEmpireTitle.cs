using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Layer;

public class EmpireCore
{
    public long id { get; set; }
    public long empire_id { get; set; } = -1L;
    public long false_core_against_empire_id { get; set; } = -1L;
    public long culture { get; set; }
    // Stable EmpireCraft culture key inherited by de jure kingdom titles.
    public string default_culture { get; set; } = "";
    public bool culture_locked { get; set; }
    public string name { get; set; }
    // 给各文化配的名字(见 CultureNames)：键是文化，眼下的默认文化换了名字跟着换
    public Dictionary<string, string> name_history { get; set; }
    public bool ShouldSerializename_history() => name_history != null && name_history.Count > 0;
    // 剧本写好的各文化名已经记上(旧存档补过也算)，不再补
    public bool names_seeded { get; set; }
    public bool ShouldSerializenames_seeded() => names_seeded;
    public double create_timestamp { get; set; }
    public long CoreCapital { get; set; }
    // 首府是剧本给的、还没有哪朝真正坐过(越的首府是南京，起家两广的王朝还没打到那里)：不算旧都，没握着不叫失都，
    // 头一回坐进去是定都不是还都。坐进去了、另定了京师(SetCoreCapital)就清掉；旧存档没有这一项，照旧当旧都
    public bool capital_unseated { get; set; }
    public bool ShouldSerializecapital_unseated() => capital_unseated;
    // 迁都前的都城(营宫殿迁都时记下；世界地图剧本里明的南京)：留都，行多京时作陪京(见 MultiCapitalSystem.CandidateCapitals)；-1 没有
    public long former_capital { get; set; } = -1L;
    public List<(double time, long titleId)> titlesRecord;
    public List<long> empire_history_ids = new List<long>();
    // —— 军阀时期(见 WarlordEraSystem) ——
    // 第一次被现代政体统一(控制 80% 以上城市)的时间；-1 = 从未被现代政体统一过
    public double modern_unified_at { get; set; } = -1d;
    // 统一后再次分裂的起点；-1 = 当前处于统一状态
    public double fragmented_since { get; set; } = -1d;
    // 分治已成定局(分裂满设定年数)：各国恢复正常国号
    public bool split_recognized { get; set; }
    // 各理念的代表政府都已正式建政、彼此不动干戈的起点(相持够久互相承认，见 WarlordEraSystem.TryRecognizeStandoff)；-1 = 没有
    public double standoff_since { get; set; } = -1d;
    // 帝国核心范围内的中央政府；与之对立、由不同理念军阀联合组建的另一个中央政府
    public long central_empire_id { get; set; } = -1L;
    public long rival_central_empire_id { get; set; } = -1L;
    // 另立中央组建政府时会临时生成自己的帝国核心；该字段指向它正在争夺的原核心。
    // 临时核心不单独参与军阀时期扫描，胜利后销毁并继承原核心，承认分治后则解除该关系。
    public long warlord_parent_core_id { get; set; } = -1L;
    // 旧存档兼容字段。联合政府现由同一 Empire 的成员国表示，不再依赖原版 Alliance。
    public long rival_alliance_id { get; set; } = -1L;
    // 民族统一战线(见 NationalSentimentSystem)：开始时间(-1 = 没有)、最近一次仍有外敌的时间
    public double united_front_since { get; set; } = -1d;
    public double united_front_last_threat { get; set; } = -1d;
    // —— 天下(见 TianxiaSystem)：帝国核心之上的一层 ——
    // 并入的联合天下的主核心；-1 = 自成一个天下(本核心就是主核心)。以下天下的名号与天命只记在主核心上
    public long tianxia_lead_id { get; set; } = -1L;
    // 玩家给天下起的名字；空 = 按主核心名称("某天下")
    public string tianxia_name { get; set; } = "";
    // 天下基名(天下之名国号用，见 RealmNamingSystem.TianxiaBaseName)；空 = 从天下名里拆，拆不出用主核心名
    public string tianxia_base_name { get; set; } = "";
    // 玩家用神力并入、退出过天下：自动并分不再动它
    public bool tianxia_locked { get; set; }
    // 子天下名(法理台设，见 SubTianxia)：这片帝国法理是所在天下的子天下，同一天下里同名的几片连成一个；空 = 不是
    public string sub_tianxia_name { get; set; } = "";
    public bool ShouldSerializesub_tianxia_name() => !string.IsNullOrEmpty(sub_tianxia_name);
    // 子天下的亲疏：0 内藩(可并入)、1 外藩、2 远藩(见 SubTianxia.Standing)
    public int sub_tianxia_tier { get; set; } = 1;
    public bool ShouldSerializesub_tianxia_tier() => sub_tianxia_tier != 1;
    // 天下共主(受天命的国家)；-1 = 未有天命或天下无主
    public long mandate_kingdom_id { get; set; } = -1L;
    public double mandate_at { get; set; } = -1d;
    public string mandate_holder_name { get; set; } = "";
    // 天命去后天下无主的起点；-1 = 从未失过天命或已有新主
    public double mandate_lost_at { get; set; } = -1d;
    // 失天命的那一国(无主期间它正统 -5)
    public long mandate_former_kingdom_id { get; set; } = -1L;
    // 天命周期(见 TianxiaSystem.Phase)：0 治世、1 动荡、2 乱世；-1 = 还没结算过
    public int tianxia_phase { get; set; } = -1;
    public double tianxia_phase_since { get; set; } = -1d;
    // 历代受天命者(天下窗口"历代共主")
    public List<MandateRecord> mandate_history { get; set; }
    // 兼属(见 DeJureShareSystem)：另算进本帝国法理的王国法理；本帝国法理另兼属的天下(记主核心)
    public List<EmpireCraft.Scripts.GeneralSystems.DeJureShare> shared_titles { get; set; }
    public List<EmpireCraft.Scripts.GeneralSystems.DeJureShare> shared_tianxia { get; set; }
    public bool ShouldSerializeshared_titles() => shared_titles != null && shared_titles.Count > 0;
    // 历朝握过的王国法理(法理 id → 最后一回握着的时间；见 HuaxiaClaims，前朝旧疆之名)
    public Dictionary<long, double> held_titles { get; set; }
    public bool ShouldSerializeheld_titles() => held_titles != null && held_titles.Count > 0;
    public bool ShouldSerializeshared_tianxia() => shared_tianxia != null && shared_tianxia.Count > 0;

    // 法理图层上手动定的颜色(DeJureMap 调色板里第几色)；-1 自动着色
    public int map_color { get; set; } = -1;
    public bool ShouldSerializemap_color() => map_color >= 0;

    public bool SetCoreCapital(City city)
    {
        if (city.isRekt())  return false;
        CoreCapital = city.id;
        capital_unseated = false;
        return true;
    }
    public City GetCoreCapital()
    {
        return World.world.cities.get(CoreCapital);
    }
    // 有哪朝坐过的京师(失都、行在、还都认它)；剧本给的首府还没人坐过时为空
    public City GetSeatedCapital() => capital_unseated ? null : GetCoreCapital();
    public bool AddTitle(KingdomTitle title)
    {
        if (title == null || title.isRekt()) return false;
        titlesRecord ??= new List<(double time, long titleId)>();
        if (titlesRecord.Any(a => a.titleId == title.id)) return false;
        titlesRecord.Add((World.world.getCurWorldTime(), title.id));
        EmpireCraft.Scripts.GeneralSystems.TitleAffinitySystem.Touch();
        return true;
    }
    public bool RemoveTitle(KingdomTitle title)
    {
        if (title == null) return false;
        titlesRecord ??= new List<(double time, long titleId)>();
        if (titlesRecord.All(a => a.titleId != title.id)) return false;
        titlesRecord.RemoveAll(c => c.titleId == title.id);
        EmpireCraft.Scripts.GeneralSystems.TitleAffinitySystem.Touch();
        return true;
    }
}

// 一代天下共主：哪一国、哪一姓、何时受天命、何时失天命(-1 = 至今)
public class MandateRecord
{
    public long kingdom_id { get; set; } = -1L;
    public string kingdom_name { get; set; } = "";
    public string dynasty { get; set; } = "";
    public double claimed_at { get; set; } = -1d;
    public double lost_at { get; set; } = -1d;
    // 坐着这一代天命的各姓(始祖宗族 id)：受命那一姓，坐着天命篡位、承统的后来各姓(见 TianxiaSystem.NoteHouse)。
    // 旧存档没有，按 dynasty 同名认(见 MandateLedger)
    public List<long> house_ids { get; set; }
    public bool ShouldSerializehouse_ids() => house_ids != null && house_ids.Count > 0;
}
