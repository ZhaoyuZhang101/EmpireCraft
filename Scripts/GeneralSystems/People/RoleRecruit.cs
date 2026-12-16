using System;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 纯净地图下"从人口里找一个人来顶角色"的统一写法(2026-12-03 朝堂人物纯数据化第 7 期收尾)：
// 继承会议的宗室远支与庶民、教宗与对立教宗、自由市市长与主教、共主下封的藩君、神力封的名将名臣、立教者、宗教改革者、
// 殖民总督、民变与起义首领……以前各处 CityPopulationSystem.SpawnOfficial 一类从人口生成一个实体。纯净地图下改成
// 记一位新人入谱(PersonRecruit，不生成实体、不从人口里扣——他本来就算在这座城的人口里)，再按下游要什么分两种用法：
//   · Record / OfClass / RebelLeader / Cadet：只要这个人(任官、立储、按人立国，见 KingdomFounding.Found)，不落成；
//   · Body：下游还只收实体(原版即位、改信、加特质……)，这一刻从族谱落成(PersonRef.Take)，没办成调用方 PersonRef.Release(actor, fresh)；
//     办成了的由各自的并回收回人口(君主见 KingdomRulers，其余见落成的办事租约)。
// 有小人模式(不是纯净地图)照旧从人口生成实体，两条路都留着(Body 的有小人分支就是原来的 SpawnOfficial)
public static class RoleRecruit
{
    // 纯净地图(新人入谱这条路只在纯净地图下走)
    public static bool Active => PureMapMode.Enabled;

    // 记一位新人入谱(同 OfficePeople.Recruit，只是不进候补官员名册)：人物表条目立刻建好、才干按所在城补上。
    // group：从哪组背景人口出(种族、文化、阶层照它)；不给照出身抽
    // alone：要一位没有家世的新人(编进别家的宗室远支用)
    public static PersonView Record(City city, PersonRecruit.Kind kind = PersonRecruit.Kind.Scholar, PopGroup group = null, bool alone = false)
    {
        if (city?.data == null || city.isRekt()) return default;
        PersonalClanIdentity identity = PersonRecruit.Record(city, kind, group, alone);
        if (identity == null) return default;
        EmpireCraft.Scripts.Data.Person record = People.Track(identity);
        if (record != null)
        {
            if (record.city <= 0) record.city = city.data.id;
            People.FillStats(record, city);
        }
        return PersonView.Of(identity);
    }

    // 某阶层的一人(社会起义推举首领，同 CityPopulationSystem.SpawnCivilianOfClass)：城里没有这一阶层的背景人口就没有
    public static PersonView OfClass(City city, SocialClass socialClass)
    {
        if (city?.data == null || city.isRekt() || city.kingdom == null) return default;
        PopGroup group = CityPopulationSystem.DrawBackground(city, candidate => candidate.Background >= 1f &&
                                                                               candidate.social_class == socialClass &&
                                                                               !string.IsNullOrEmpty(candidate.species));
        return group == null ? default : Record(city, PersonRecruit.Kind.Scholar, group);
    }

    // 民变首领(同 CityPopulationSystem.SpawnRebelLeader)：农人优先，没有就随便哪组
    public static PersonView RebelLeader(City city)
    {
        if (city?.data == null || city.isRekt() || city.kingdom == null) return default;
        PopGroup group = CityPopulationSystem.DrawBackground(city, candidate => candidate.Background >= 1f &&
                                                                               !string.IsNullOrEmpty(candidate.species) &&
                                                                               candidate.social_class.IsPeasantry())
                         ?? CityPopulationSystem.DrawBackground(city, candidate => candidate.Background >= 1f &&
                                                                                  !string.IsNullOrEmpty(candidate.species));
        return group == null ? default : Record(city, PersonRecruit.Kind.Scholar, group);
    }

    // 民变带头的人，两种模式通用：纯净地图下记一位新人入谱(不落成，按人立国见 KingdomFounding.Found)，
    // 别的无小人模式照旧从背景人口生成实体(CityPopulationSystem.SpawnRebelLeader)；有小人模式没有
    public static PersonView Rebel(City city) =>
        Active ? RebelLeader(city) : PersonView.Of(CityPopulationSystem.SpawnRebelLeader(city));

    // 宗室远支入继(同 VirtualGenealogySystem.SpawnCadet)：从都城人口记一位新人，编进这一族、改用这一族的姓，记一笔大事
    public static PersonView Cadet(Kingdom kingdom, SpecificClan clan)
    {
        if (kingdom?.capital == null || clan == null) return default;
        PersonView person = Record(kingdom.capital, alone: true);
        PersonalClanIdentity identity = person.Identity;
        if (identity == null) return default;
        try
        {
            SpecificClan house = identity._specificClan;
            // 入了宗室就是这一族的正支：可添丁、按本族的姓(见 SurnameInheritanceSystem.EnforceClanSurname)
            identity.is_main = true;
            SpecificClanManager.MoveToClan(identity, clan);
            // 入谱时自立的那一户只有他一人，挪走后空了，撤掉
            if (house != null && house != clan && house.LivingPeople.Count == 0 && house.SnapshotPeople().Length == 0)
                SpecificClanManager.RemoveClan(house.id);
            SurnameInheritanceSystem.EnforceClanSurname(identity);
            // 宗室远支也有生父：接上本族的谱
            FamilyRoots.Link(clan, identity);
            person = PersonView.Of(identity);
            string text = string.Format(LM.Get("virtual_heir_cadet_history"), kingdom.GetKingdomName(), person.Name);
            Layer.Empire empire = kingdom.IsEmpire() ? kingdom.GetEmpire() : null;
            if (empire != null) EventRecorder.Record(empire, text, person);
            else EventRecorder.Record(kingdom, text, person);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][虚拟族谱] 宗室旁支入谱失败: {exception.Message}");
        }
        return person;
    }

    // 记一位新人并为办事落成(下游只收实体的)。纯净地图之外照旧从人口生成(CityPopulationSystem.SpawnOfficial，fresh 为假)。
    // fresh：是这时从族谱落成的——没办成调用方 PersonRef.Release(actor, fresh) 并回(人照旧在谱)
    public static Actor Body(City city, Kingdom realm, out bool fresh)
    {
        fresh = false;
        if (city?.data == null || city.isRekt()) return null;
        if (!Active) return CityPopulationSystem.SpawnOfficial(city, realm ?? city.kingdom);
        return Embody(Record(city), out fresh);
    }

    // 已入谱的人为办事落成(有实体的直接用)
    public static Actor Embody(PersonView person, out bool fresh, Func<Actor, bool> fit = null)
    {
        fresh = false;
        if (!person.Exists) return null;
        if (person.Body != null) return person.Body;
        return person.Identity == null ? null : PersonRef.Take(person.Identity, fit, out fresh);
    }
}
