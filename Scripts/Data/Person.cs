using System.Collections.Generic;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.Data;

// 人物表里的一个人(纯数据，见 GeneralSystems/People/People)。字段对齐独立仓库 Core/Entities/Entities.cs 的 Person
// (编号、名、性别、生卒、父母配偶、宗族、所在城、君位、名望、钱、战利、四项才干、特质、宗教、文化)，另加外貌与族谱身份。
//   · 编号用原版人物的编号池：地图上有实体的人 = 实体编号；凭空造的人从原版编号池取号(见 People.NewId)，永不重号；
//   · 族谱(PersonalClanIdentity)只管宗族亲属与生平，按 identity 对上这里；
//   · 地图上有实体时各字段按实体定期同步(见 People.Sync)，没有实体(虚拟族人、故人)时就是这里记的。
public class Person
{
    public long id = -1L;
    // 长相的种子：建条目时的编号，以后不变——头型没定(-1)时按它散列(同原版按编号散列)；虚拟族人落成新实体、改了编号，头像还是那张脸
    public long seed = -1L;
    // 全名(显示用)与名(不带姓，独立仓库的 Given)
    public string name = "";
    public string given = "";
    public ActorSex sex;
    // 生、卒(世界时间)；卒 < 0 为在世；生 < 0 为不知道(旧档族谱里的故人)
    public double birth = -1d;
    public double death = -1d;
    // 亲属：人物编号
    public long father = -1L, mother = -1L, spouse = -1L;
    // 族谱身份(PersonalClanIdentity.id)与宗族(SpecificClan.id)
    public long identity = -1L;
    public long clan = -1L;
    // 存档用：名字、性别、种族、宗族同族谱上的一样，没写，读时照族谱补(见 People.Save、People.Load)
    public bool by_kin;
    // 所在城、所属国(独立仓库的 City、Throne/Realm)
    public long city = -1L, kingdom = -1L;
    // 做过君主(画头像时戴冠；本人在位时看实体)、任过官(死后留在表里)
    public bool ruled;
    public bool served;
    public int renown, money, loot;
    // 治事、武略、智谋、外交(原版 stats 的 stewardship / warfare / intelligence / diplomacy，有实体时按实体取)
    public int stewardship, warfare, intelligence, diplomacy;
    public List<string> traits;
    public long religion = -1L, culture = -1L;
    // 原版亚种、语言对象的编号(2026-12-03 第 7 期收尾)：有实体时按实体记；从没有过实体的人入谱时随所在城(城的主亚种同种族才随)。
    // 城市忠诚的亚种项、城的语言随城主都按它(见 CityLeaderBonus)；对象没了就当不知道
    public long subspecies = -1L, language = -1L;

    // —— 外貌(照原版画头像，见 UI/Components/People/PersonAvatar) ——
    // 种族资产 id、亚种的变异皮(SubspeciesTrait id，没有为空)、头型编号(-1 按人物编号散列，同原版)、表型与肤色深浅
    public string species;
    public string skin;
    public int head = -1;
    public int phenotype, shade;
    // 长相定下来了没有(有过实体的、随上了父母族人的)；没有的等父母族人进了表再随
    public bool dressed;
    // 有过实体(长相照实体，不再掷)；凭空的人(族谱先祖、从没落成过的虚拟族人)按自己的种子掷长相，looks 是掷法的版本
    public bool bodied;
    public int looks;
    // 衣服的国色(ColorAsset id)：有实体时按所属国记下，国亡了还在；凭空的人按本族所在的国
    public string color;

    [JsonIgnore] public bool Alive => death < 0d;
    // 画头像按的种子(没记的就是编号)
    [JsonIgnore] public long Seed => seed > 0 ? seed : id;

    public bool ShouldSerializeseed() => seed > 0 && seed != id;
    public bool ShouldSerializeby_kin() => by_kin;
    public bool ShouldSerializename() => !by_kin;
    public bool ShouldSerializesex() => !by_kin;
    public bool ShouldSerializespecies() => !by_kin;
    public bool ShouldSerializegiven() => !by_kin && !string.IsNullOrEmpty(given);
    public bool ShouldSerializebirth() => birth >= 0d;
    public bool ShouldSerializedeath() => death >= 0d;
    public bool ShouldSerializefather() => father > 0;
    public bool ShouldSerializemother() => mother > 0;
    public bool ShouldSerializespouse() => spouse > 0;
    public bool ShouldSerializeidentity() => identity > 0;
    public bool ShouldSerializeclan() => !by_kin && clan > 0;
    public bool ShouldSerializecity() => city > 0;
    public bool ShouldSerializekingdom() => kingdom > 0;
    public bool ShouldSerializeruled() => ruled;
    public bool ShouldSerializeserved() => served;
    public bool ShouldSerializedressed() => dressed;
    public bool ShouldSerializebodied() => bodied;
    public bool ShouldSerializelooks() => looks != 0;
    public bool ShouldSerializecolor() => !string.IsNullOrEmpty(color);
    public bool ShouldSerializerenown() => renown != 0;
    public bool ShouldSerializemoney() => money != 0;
    public bool ShouldSerializeloot() => loot != 0;
    public bool ShouldSerializestewardship() => stewardship != 0;
    public bool ShouldSerializewarfare() => warfare != 0;
    public bool ShouldSerializeintelligence() => intelligence != 0;
    public bool ShouldSerializediplomacy() => diplomacy != 0;
    public bool ShouldSerializetraits() => traits != null && traits.Count > 0;
    public bool ShouldSerializereligion() => religion > 0;
    public bool ShouldSerializeculture() => culture > 0;
    public bool ShouldSerializesubspecies() => subspecies > 0;
    public bool ShouldSerializelanguage() => language > 0;
    public bool ShouldSerializeskin() => !string.IsNullOrEmpty(skin);
    public bool ShouldSerializehead() => head >= 0;
    public bool ShouldSerializephenotype() => phenotype != 0;
    public bool ShouldSerializeshade() => shade != 0;
}
