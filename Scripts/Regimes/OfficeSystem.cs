using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.Regimes;
public enum OfficerPowerType
{
    宗教,     //宗教扩张加成
    天子智教,  //增加天子智力
    天子政教,  //添加皇帝diplomacy
    天子护理,  //天子健康
    备选,     //国王候补
    拟定,     //拟定开战，制度转换
    审核,     //同意或驳回政策
    执行,     //开战，外交执行
    人事,     //官员任免
    财政,     //增加基础财政收入
    礼仪,     //增加周边国家好感度
    军事,     //加强军队攻击力
    司法,     //减少叛乱和腐败
    建设,     //加快建设速度
    教育,     //国民基础智力增加
    生育      //为皇帝诞下子嗣
}
public class BureauSetting
{
    public string pre;
    public int type;
    public string description;
    public List<OfficerPowerType> powers;
    public int merit;
    public int honorary;
    public bool select_from_local;
    public List<string> condition;
    public LeaderSelectMethod leader_select_method;
    public List<string> require_traits;
    // Central offices are department heads by default; false explicitly marks a permanent deputy/administrative post.
    public bool? political_appointment;
    public CityType city_type;
    // Optional display suffix overrides; city_type continues to select city offices.
    public string city_suffix_key;
    public string capital_city_suffix_key;
    // Optional culture-specific overrides for shared government templates.
    public Dictionary<string, string> city_suffix_keys_by_culture;
    public Dictionary<string, string> capital_city_suffix_keys_by_culture;
}

public class BureauConfig
{
    public List<BureauSetting> cores;
    public List<BureauSetting> division;
    public List<BureauSetting> harems;
    public Dictionary<KingdomType, BureauSetting> kingdoms;
    public Dictionary<CityType, BureauSetting> cities;
    public Dictionary<ArmyOfficialType, BureauSetting> armies;
}

public static class OfficeManager
{
    public static Dictionary<long, OfficeObject> Offices = new();
    public static bool Remove(long pOfficeID)
    {
        var res = Offices.Remove(pOfficeID);
        return res;
    }

    // 撤掉一个官职，挂在上面的人一并卸任(以前只删官职，人身上还留着"在任"和官身里的官职编号)
    public static void RemoveAndRetire(long pOfficeID)
    {
        if (!Offices.TryGetValue(pOfficeID, out OfficeObject office)) return;
        Actor holder = office == null || office.actor_id < 0 ? null : World.world?.units?.get(office.actor_id);
        if (holder?.data != null && !holder.isRekt() && holder.GetOrCreate().OfficeId == pOfficeID)
        {
            holder.EndOffice();
            if (holder.HasOfficeIdentity() && holder.GetIdentity()?.GetOfficeId() == pOfficeID) holder.GetIdentity().RemoveOffice();
        }
        // 纯数据的官员(纯净地图)同样卸任
        else office?.ReleaseVirtualHolder();
        Offices.Remove(pOfficeID);
    }

    // 清掉没有主人的官职：存活国家、存活城市、未解散帝国的中央机构(含后宫)、仍在的原版军队之外的官职都删掉，
    // 挂在上面的人一并卸任。以前国家灭亡、城市被毁、帝国解散、军队解散后旧官职一直留着；
    // 军队官职的归属不进存档，读档后认不回来又新建一份；中央机构每次重建还把每个官职登记两次。
    // 本地存档里官职表有 11157 条，真正有人在任的只有 92 条。读档后、存档前与游戏中每分钟各清一次
    public static int Prune()
    {
        if (World.world?.kingdoms == null || Offices.Count == 0) return 0;
        var live = new HashSet<long>();
        foreach (Kingdom kingdom in World.world.kingdoms)
            if (kingdom?.data != null && !kingdom.isRekt()) live.Add(kingdom.GetOfficeID());
        foreach (City city in World.world.cities)
            if (city?.data != null && !city.isRekt()) live.Add(city.GetOfficeID());
        if (ModClass.EMPIRE_MANAGER != null)
            foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            {
                CenterOffice center = empire?.data?.centerOffice;
                if (center == null || empire.IsArchived() || empire.isRekt()) continue;
                foreach (long id in center.CoreOffices ?? new List<long>()) live.Add(id);
                foreach (long id in center.Divisions ?? new List<long>()) live.Add(id);
                foreach (long id in center.Harems ?? new List<long>()) live.Add(id);
            }
        var stale = new List<long>();
        foreach (KeyValuePair<long, OfficeObject> pair in Offices)
        {
            if (live.Contains(pair.Key)) continue;
            if (pair.Value?.meta_object is Army army && !army.isRekt()) continue;
            stale.Add(pair.Key);
        }
        foreach (long id in stale)
        {
            Actor holder = Offices[id]?.GetActor();
            if (holder?.data != null && !holder.isRekt() && holder.GetOrCreate().OfficeId == id)
            {
                holder.EndOffice();
                if (holder.HasOfficeIdentity() && holder.GetIdentity()?.GetOfficeId() == id) holder.GetIdentity().RemoveOffice();
            }
            else Offices[id]?.ReleaseVirtualHolder();
            Offices.Remove(id);
        }
        if (stale.Count > 0) LogService.LogInfo($"[EmpireCraft][官职] 清掉没有主人的官职 {stale.Count} 条，剩 {Offices.Count} 条");
        return stale.Count;
    }

    private static float _pruneAt;

    // 游戏中每分钟清一次
    public static void Tick()
    {
        if (World.world == null || !Config.game_loaded || SmoothLoader.isLoading() || UnityEngine.Time.unscaledTime < _pruneAt) return;
        _pruneAt = UnityEngine.Time.unscaledTime + 60f;
        Prune();
        ReviewVirtualHolders();
    }

    // 纯数据官员的在任复核(纯净地图，同实体的 EmpireCraftActorCheckOffice)：下了狱、被禁锢、成了妃嫔或在位君主的配偶、
    // 不再成年的卸任，另选他人。每分钟随清官职表走一遍。
    // 任上的人已故(族谱身故、实体死后已移除)或查无此人的(各模式)：官位出缺、记入历任——身故时身故入口已卸任(见 PersonDeath)，
    // 这里兜底旧档与漏网的，不再跳过死者(以前官位一直挂着死人)。君主之位(与有小人模式的城主之位)要实体，交原版与继承
    public static void ReviewVirtualHolders()
    {
        if (Offices.Count == 0 || World.world?.units == null) return;
        foreach (OfficeObject office in Offices.Values.ToList())
        {
            if (office == null || office.actor_id <= 0) continue;
            if (!office.RequiresBody && HolderGone(office))
            {
                // 纯数据君主查无此人：走离位入口(记先君、排储君、记空位，见 KingdomRulers.Vacate)，不只是清官位
                if (office.ThroneRealm is Kingdom vacated && KingdomRulers.DataMode(vacated)) KingdomRulers.Vacate(vacated);
                else office.RemoveActor();
                continue;
            }
            if (!PureMapMode.Enabled) continue;
            PersonView holder = office.GetHolder();
            if (!holder.Virtual || office.StillServes(holder)) continue;
            office.ReleaseVirtualHolder();
        }
    }

    // 官位上记着的人不在了：地图上没有这个实体(刚死、还没移除的交给身故入口与原版)，族谱、人物表里也不在世
    private static bool HolderGone(OfficeObject office)
    {
        Actor body = World.world.units.get(office.actor_id);
        if (body != null) return false;
        return !PersonView.Of(office.actor_id, -1L).Alive;
    }
    public static List<OfficerPowerType> AllPower = new List<OfficerPowerType>
    {
        OfficerPowerType.财政, OfficerPowerType.人事, OfficerPowerType.军事, OfficerPowerType.审核, 
        OfficerPowerType.宗教, OfficerPowerType.执行, OfficerPowerType.教育, OfficerPowerType.礼仪,
        OfficerPowerType.司法, OfficerPowerType.天子护理, OfficerPowerType.天子政教, OfficerPowerType.天子智教,
        OfficerPowerType.建设, OfficerPowerType.生育
    };
}
public class OfficeObject
{
    public long OfficeID { get; set; }
    public double timestamp { get; set; }
    public int officeType { get; set; }
    public bool? political_appointment { get; set; }
    public long actor_id { get; set; } = -1L;
    public string pre { get; set; } = "";
    public int merit { get; set; }
    public List<OfficerPowerType> powers { get; set; }
    public int honorary { get; set; }
    [JsonIgnore]
    public NanoObject meta_object { get; set; } = null;

    public double last_pregnant_timestamp { get; set; } = -1L;

    public bool select_from_local { get; set; } = false;
    public LeaderSelectMethod leader_select_method { get; set; }
    public bool is_local { get; set; } = false;
    public RegimeType regimeType { get; set; }
    public PeerageType peerageType { get; set; } = PeerageType.Civil;
    public List<string> require_traits { get; set; } = new List<string>();
    public List<string> history_officers = new List<string>();
    
    public string GetName(NanoObject pNano = null)
    {
        string officePrefix = pre ?? "";
        bool flag = officePrefix.Contains("_all");
        string preX = string.IsNullOrEmpty(officePrefix) ? "" : LM.Get(officePrefix);
        if (pNano is Army army && army._city?.data != null)
        {
            string cityName = army._city.GetCityName();
            if (!string.IsNullOrWhiteSpace(cityName)) preX = cityName;
        }
        else switch (pNano?.meta_type)
        {
            case MetaType.Kingdom:
                Kingdom kingdom = (Kingdom)pNano;
                if (kingdom.data != null)
                {
                    string kingdomName = kingdom.GetKingdomName();
                    if (!string.IsNullOrWhiteSpace(kingdomName)) preX = kingdomName;
                }
                break;
            case MetaType.City:
                City city = (City)pNano;
                if (city.data != null)
                {
                    string cityName = city.GetCityName();
                    if (!string.IsNullOrWhiteSpace(cityName)) preX = cityName;
                }
                break;
        }
        string post = LM.Get(EmpireCraft.Scripts.GeneralSystems.DynastyNaming.RankKey(regimeType, officeType,
            pNano ?? meta_object)) ?? "";
        if (flag) return post;
        // 封国国君的官称：单字国名补“国”(湘国侯)
        return pNano?.meta_type == MetaType.Kingdom
            ? EmpireCraft.Scripts.GameClassExtensions.ActorExtension.JoinRealmRank(preX, post)
            : preX + post;
    }
    public void DetectPower(Empire empire)
    {
        var officer = GetActor();
        // 纯数据的官员(纯净地图)：权能按人物才干算(见 OfficePeople.CalcPower)，司生育的女官按族谱给君主记子女
        PersonView data = officer == null ? GetHolder() : default;
        if (data.Virtual)
        {
            DetectPower(empire, data);
            return;
        }
        foreach (var power in powers)
        {
            var newAddition = officer.CalcPower(power, empire);
            empire.data.additions.Add(newAddition);
            if (power == OfficerPowerType.生育)
            {
                if (officer.isRekt()) return;
                if (GetPregnantYear() > 2)
                {
                    var kingdom = (Kingdom) meta_object;
                    // 君主眼下有实体才走原版的生养(没有实体的君主照族谱婚配添丁，见 RoyalHouseSystem)
                    Actor lord = kingdom?.RulerBody();
                    if (lord != null)
                    {
                        // 原版几岁就算成年：君主与女官都到生养的年纪(见 RealisticAgeSystem.MinParentAge)
                        if (RealisticAgeSystem.OldEnoughToParent(officer) && RealisticAgeSystem.OldEnoughToParent(lord) &&
                            RealisticAgeSystem.YoungEnoughToParent(officer) && RealisticAgeSystem.YoungEnoughToParent(lord) &&
                            OverallHelperFunc.HasChangeToGiveBirth(officer, lord) && RoyalHouseSystem.CanBirth(lord))
                        {
                            BabyMaker.makeBaby(lord, officer); 
                        } 
                    }
                    last_pregnant_timestamp = World.world.getCurWorldTime();
                }
            }
        }
    }

    // 没有实体的官员的权能。司生育的女官：两年一回，女官与君主都在生养的年纪、君主还能添孩子(RoyalHouseSystem.CanBirth)，
    // 按族谱给君主记一个虚拟子嗣，生母记女官的族谱身份(VirtualGenealogySystem.AddRoyalChild，同后宫里没有实体的妃嫔)
    private void DetectPower(Empire empire, PersonView officer)
    {
        foreach (var power in powers)
        {
            empire.data.additions.Add(OfficePeople.CalcPower(officer, power, empire));
            if (power != OfficerPowerType.生育 || GetPregnantYear() <= 2) continue;
            Actor king = (meta_object as Kingdom)?.RulerBody();
            if (king?.data != null && !king.isRekt() && king.isAlive() && officer.Identity != null && officer.Sex != king.data.sex &&
                officer.Age >= DataParentAge && officer.Age <= RealisticAgeSystem.MotherAgeMax &&
                RealisticAgeSystem.OldEnoughToParent(king) && RealisticAgeSystem.YoungEnoughToParent(king) &&
                RoyalHouseSystem.CanBirth(king) && UnityEngine.Random.value < DataBirthChance &&
                VirtualGenealogySystem.AddRoyalChild(king, officer.Identity))
                RoyalHouseSystem.NoteBirth(king, null);
            last_pregnant_timestamp = World.world.getCurWorldTime();
        }
    }

    // 没有实体的女官生养的起始年纪、两年一回怀上的机会(实体按原版生育率掷，约一半)
    private const int DataParentAge = 16;
    private const float DataBirthChance = 0.5f;

    public int GetPregnantYear()
    {
        if (last_pregnant_timestamp == -1L)
        {
            return 999;
        }

        return Date.getYearsSince(last_pregnant_timestamp);
    }
    public string GetOfficeName(NanoObject pNano = null)
    {
        string officePrefix = pre ?? "";
        var flag = officePrefix.Contains("full")||officePrefix.Contains("all");
        var preX = LM.Get(EmpireCraft.Scripts.GeneralSystems.DynastyNaming.RankKey(regimeType, officeType,
            pNano ?? meta_object));
        if (flag) preX = LM.Get(officePrefix);
        switch (pNano?.meta_type)
        {
            case MetaType.Kingdom:
                Kingdom kingdom = (Kingdom)pNano;
                if (kingdom.data != null && !string.IsNullOrWhiteSpace(kingdom.data.name))
                    preX = kingdom.data.name;
                break;
            case MetaType.City:
                City city = (City)pNano;
                if (city.data != null && !string.IsNullOrWhiteSpace(city.data.name))
                    preX = city.data.name;
                break;
        }
        return preX ?? "";
    }
    public void InitialOffice(BureauSetting config, Action action = null, bool isNew = true)
    {
        officeType = config.type;
        political_appointment = config.political_appointment;
        timestamp = World.world.getCurWorldTime();
        pre = config.pre;
        merit = config.merit;
        honorary = config.honorary;
        require_traits = config.require_traits;
        select_from_local = config.select_from_local;
        leader_select_method = config.leader_select_method;
        powers = config.powers;
        history_officers = new List<string> {};
        if (isNew)
        {
            OfficeID = OverallHelperFunc.IdGenerator.NextId();
            OfficeManager.Offices.Add(OfficeID, this);
        }
    }

    // 重建官署时沿用的官职：只换配置(选法、权力、名号前缀……)，在任的人、任期、历任不动
    public void ApplyConfig(BureauSetting config)
    {
        officeType = config.type;
        political_appointment = config.political_appointment;
        pre = config.pre;
        merit = config.merit;
        honorary = config.honorary;
        require_traits = config.require_traits;
        select_from_local = config.select_from_local;
        leader_select_method = config.leader_select_method;
        powers = config.powers;
    }

    // 这个人能不能任这个官(SetActor 的门槛)。选人时先过一遍：以前选中妃嫔、君主配偶这类任不上的人，
    // SetActor 不声不响地拒掉，下一轮又选中同一人，官位一直空着
    public bool Accepts(Actor actor)
    {
        if (is_local && meta_object is Kingdom constitutionalCore && constitutionalCore.IsEmpire() &&
            ConstitutionalSuccessionSystem.ThroneBound(constitutionalCore.GetEmpire()) &&
            !ConstitutionalSuccessionSystem.CanInherit(constitutionalCore.GetEmpire(), actor)) return false;
        if (actor == null) return false;
        // 世袭君位按血统传给继承人，不是任官：罢官禁锢(本人连同子孙不得出仕，见 EmpireLawSystem)管不着即位，只看活着、没在押。
        // 用户 2026-11-10 "继任者不当皇帝"：储君早年贪污被罢官禁锢，先帝驾崩后任他为帝在这里被拒，继承人又不换，皇位一直空着
        if (InheritsThrone(actor))
        {
            if (actor.isRekt() || !actor.isAlive() || actor.IsWarMachine() ||
                EmpireCraft.Scripts.GeneralSystems.EmpireLaw.EmpireLawSystem.IsImprisoned(actor)) return false;
        }
        else if (!actor.CanServeOffice(GetOfficeKingdom(actor))) return false;
        // 君主之位以外的官职(城主、朝官)只任成年人；君主可以是幼主(用户 2026-10-17 选"国君可以是幼主，城主不行")
        if (!actor.isAdult() && !(meta_object is Kingdom ruler && ruler.GetOffice() == this)) return false;
        // 后宫以外的官职不任用妃嫔与在位君主的配偶；君主之位(本国的君主官职)不受影响
        if (leader_select_method != LeaderSelectMethod.Harem && !(meta_object is Kingdom ruled && ruled.GetOffice() == this) &&
            actor.IsHaremOrConsort()) return false;
        // 后宫只收与君主异性、没有别的配偶的(见 OfficeSelector.HaremAccepts)
        if (leader_select_method == LeaderSelectMethod.Harem && !OfficeSelector.HaremAccepts(this, PersonView.Of(actor))) return false;
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(actor) ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(meta_object)) return false;
        return true;
    }

    // 要实体才能坐的官位：君主(会调原版 setKing)、有小人模式的城主(会调原版 setLeader)。读档后还没挂回城、国的本地官职也算
    // (认不出是哪种，读档时已当场挂回，见 CityLeaders.ReattachOffices)；军中官职、中枢(含后宫)不要实体(2026-12-01 第 7 期)，
    // 纯净地图下城主之位也不要(2026-12-02 第 7 期第 4 步：城主是纯数据人，原版 City.leader 留空，见 CityLeaders)
    // 君主之位在"君主改纯数据"的国里也不要(2026-12-02 第 7 期第 5 步：君主是国官职的任上者，原版 Kingdom.king 留空，见 KingdomRulers.DataMode)
    [JsonIgnore]
    public bool RequiresBody => is_local && !(meta_object is Army) && !(meta_object is City seat && CityLeaders.DataMode(seat)) &&
                                !(meta_object is Kingdom realm && KingdomRulers.DataMode(realm));

    // 这条官职是哪国的君主之位(不是君位为空)。读档后国官职当场挂回(见 KingdomRulers.ReattachOffices)，挂回前认不出
    [JsonIgnore]
    public Kingdom ThroneRealm => is_local && meta_object is Kingdom realm && realm.GetOffice() == this ? realm : null;

    // 按人认的门槛(同 Accepts(Actor))：有实体的照实体；没有实体的只任不要实体的官位，按族谱判——在世、成年、
    // 能出仕(不在押、没被禁锢，见 ActorExtension.CanServeOffice(PersonView))；后宫以外不任妃嫔与在位君主的配偶
    public bool Accepts(PersonView person)
    {
        if (person.Body != null) return Accepts(person.Body);
        if (!person.Virtual || person.Identity == null || RequiresBody) return false;
        // 君主之位(君主改纯数据的国，见 KingdomRulers)：同 Accepts(Actor) 的两条例外——可以是幼主；世袭的继承人不看罢官禁锢，只看在押。
        // 万世一系的皇位要照实体查血统(ConstitutionalSuccessionSystem.CanInherit 只收实体)，没有实体的先不收(即位那一刻落成，见 KingdomRulerSummon)
        if (ThroneRealm is Kingdom throne)
        {
            if (throne.IsEmpire() && ConstitutionalSuccessionSystem.ThroneBound(throne.GetEmpire())) return false;
            bool inherits = throne.GetHeirPerson().Identity?.id == person.Identity.id &&
                            throne.GetRegime()?.GetLeaderSelectMethod() == LeaderSelectMethod.Succession;
            if (inherits
                    ? EmpireCraft.Scripts.GeneralSystems.EmpireLaw.EmpireLawSystem.IsImprisoned(person.Identity)
                    : !person.CanServeOffice(throne)) return false;
            return !EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(meta_object);
        }
        if (!person.Adult || !person.CanServeOffice(GetOfficeKingdom(null) ?? person.Kingdom)) return false;
        if (leader_select_method == LeaderSelectMethod.Harem ? !OfficeSelector.HaremAccepts(this, person) : IsConsort(person.Identity)) return false;
        return !EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(meta_object);
    }

    // 任上的纯数据官员还任得了(同 EmpireCraftActorCheckOffice：按所在国判能不能出仕、成年；后宫以外不任妃嫔与在位君主的配偶)
    public bool StillServes(PersonView person)
    {
        if (person.Body != null) return true;
        // 君主之位不是任官：在世就还是君主(幼主、被禁锢过的照旧在位；废立走 KingdomRulers.Vacate)
        if (ThroneRealm != null) return person.Alive;
        if (!person.Alive || person.Identity == null || !person.Adult || !person.CanServeOffice(person.Kingdom)) return false;
        return leader_select_method == LeaderSelectMethod.Harem || !IsConsort(person.Identity);
    }

    // 官位本身收不收没有实体的新人(选官先判这一层再记新人入谱，免得谁都任不上的官缺每轮记一位)：不要实体、不归古战争兼容模组管
    [JsonIgnore]
    public bool OpenToRecruits => !RequiresBody && !EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(meta_object);

    // 妃嫔，或在位君主的配偶(族谱上)
    private static bool IsConsort(PersonalClanIdentity identity)
    {
        if (identity.is_concubine) return true;
        PersonalClanIdentity spouse = identity.hasLover() ? SpecificClanManager.getPerson(identity.lover.identity) : null;
        return spouse != null && spouse.is_alive && PersonView.Of(spouse).IsKing;
    }

    // 这是世袭国家本国的君主之位，来的是本国的继承人
    private bool InheritsThrone(Actor actor) =>
        meta_object is Kingdom seat && seat.GetOffice() == this && seat.HasHeir() && seat.GetHeir() == actor &&
        seat.GetRegime()?.GetLeaderSelectMethod() == LeaderSelectMethod.Succession;

    public void SetActor (Actor actor)
    {
        // 神圣罗马式选帝制：选出别的成员国的君主时，他带着自家领国成为帝国中央，不调进原中央(见 HolyRomanSystem)
        if (is_local && meta_object is Kingdom electedSeat &&
            EmpireCraft.Scripts.GeneralSystems.HolyRomanSystem.TryElectHouse(electedSeat, actor)) return;
        if (!Accepts(actor)) return;
        Install(actor);
    }

    // 就任(不过门槛)：SetActor 过了门槛走这里；君主改纯数据的国里各处直接设君主(原版 setKing 的口径：设谁就是谁，不问能不能出仕)
    // 也走这里，见 KingdomRulers.Appoint。别处任官照旧用 SetActor
    internal void Install(Actor actor)
    {
        if (actor?.data == null) return;
        // 君主改纯数据的国：先记下原来在位的人(即位入口要知道换没换人，见 KingdomRulers.Seated)
        Kingdom throne = ThroneRealm;
        bool dataThrone = throne != null && KingdomRulers.DataMode(throne);
        KingdomRulers.Predecessor before = dataThrone ? KingdomRulers.Predecessor.Of(throne) : default;
        var originalActor = GetActor();
        // 幼主(GetActor 只认成年人)：君位上的未成年实体一样是原任
        if (originalActor == null && dataThrone) originalActor = KingdomRulers.HolderOf(this).Body;
        if (originalActor == actor && dataThrone && actor.IsOnOffice() && actor.GetOffice() == this)
        {
            // 已在位：不重复就任
            return;
        }
        // 已是这国的君主(共主兼领：这条君位上挂着他，主位在别国)：也是已在位。往下走会把他的主位当"别国的君位"出缺
        if (dataThrone && actor_id == actor.getID() && KingdomRulers.HolderOf(this).Id == actor_id) return;
        // 入继：他原是别国的君主，那边的君位先走离位入口出缺(见 KingdomRulers.VacateFormer)
        if (dataThrone) KingdomRulers.VacateFormer(PersonView.Of(actor), throne);
        if (dataThrone)
        {
            // 君位的原任交 KingdomRulers 卸：它分得清主位与兼领。通用那段按"原任这个人"卸——共主兼领的国上挂的是共主本人，
            // EndOffice、官身 RemoveOffice 摘的是他主位那条君位，主位国就悄悄空了；兼领的只该清这条君位上的编号
            if (actor_id > 0 && actor_id != actor.getID()) KingdomRulers.ReleaseHolder(this, false);
        }
        else if (originalActor != null && !originalActor.isRekt())
        {
            originalActor.EndOffice();
            if (originalActor.HasOfficeIdentity())
            {
                var id = originalActor.GetIdentity();
                id.RemoveOffice();
            }
            else
            {
                RemoveActor();
            }
        }
        // 原任是纯数据的官员(纯净地图)：一样卸任
        else ReleaseVirtualHolder();

        if (actor.isRekt())
        {
            return;
        }
        bool isReappointment = history_officers.Contains(actor.data.name);
        if(!actor.hasCulture())
        {
            CultureService.SyncActorToCityMainCulture(actor, actor.city ?? actor.kingdom?.capital);
        }
        actor.CheckSpecificClan();
        //初始化角色官职：科举国家的官身由科举给，没考过(宗族、职业补任或从人口补上来)的也给一份，
        //否则这些人没有官阶，也进不了派系、内阁
        // 所在国还没挂好的(建国途中就任君位)照这条君位的国判
        if ((actor.kingdom ?? throne)?.GetRegime()?.GetLeaderSelectMethod() != LeaderSelectMethod.Exam || !actor.HasOfficeIdentity())
        {
            // 从别的官位调来：换官身之前先卸那边。换上的新官身不记得旧官位，下面的 RemoveOffice 卸不到，
            // 旧官职上一直记着他的编号(看着有人、不补位；城官职上记着的还会被当成城主卸任，连现在的官位一起摘，见 CityLeaders.Stale)
            OfficeObject held = actor.IsOnOffice() ? actor.GetOffice() : null;
            if (held != null && held != this && held.actor_id == actor.getID()) held.RemoveActor();
            actor.InitialIdentity();
        }
        if (actor.HasOfficeIdentity())
        {
            var identity = actor.GetIdentity();
            if (identity != null)
            {
                if (actor.IsOnOffice())
                {
                    identity.RemoveOffice();
                }
                identity.SetOfficeId(OfficeID, actor);
                actor.addTrait("officer");
                actor.ChangeOfficialLevel(officeType);
                OfficialRankSystem.OnAppointed(actor, this);
            }
        }
        actor.StartOffice(this);
        actor_id = actor.getID();
        timestamp = World.world.getCurWorldTime();
        var empireName = "";
        if (actor?.kingdom?.IsInEmpire() ?? false)
        {
            if (actor?.kingdom?.GetEmpire()!=null)
            {
                empireName = actor?.kingdom?.GetEmpire().GetEmpireName()+" | ";
            }
        }
        var personalId = actor.GetPersonalIdentity();
        personalId?.SetOfficeName(empireName+GetName());
        // Kings and city leaders are also offices. Record their appointment here
        // once instead of creating a second king/leader-specific history entry.
        string officeHistoryKey = isReappointment ? "personal_history_office_reappointed" : "personal_history_office_started";
        actor.RecordPersonalHistory(string.Format(LM.Get(officeHistoryKey), GetName(meta_object)));
        // 本地官职还没挂回所属的城、国(meta_object 不进存档，读档后要等各自的行为检查挂回)：只记任职，不就位
        if(!is_local || meta_object == null) return;
        switch (meta_object.meta_type)
        {
            case MetaType.City:
                City city =  (City)meta_object;
                // 纯净地图下城主只是城官职的任上者，不设原版 City.leader(见 CityLeaders)：入城即可
                if (CityLeaders.DataMode(city))
                {
                    if (actor.city != city) actor.joinCity(city);
                    personalId?.SetOfficeName(GetName(city));
                    // 历任城主(原版 setLeader 记的账，纯净地图下不设原版城主，这里记)
                    CityLeaders.NoteAccession(city, actor.getID(), actor.getName());
                    break;
                }
                city.setLeader(actor, true);
                actor.joinCity(city);
                if (city?._city_tile != null)
                {
                    actor.goTo(city._city_tile);
                }
                personalId?.SetOfficeName(GetName(city));
                break;
            case MetaType.Kingdom:
                Kingdom kingdom = (Kingdom)meta_object;
                if (kingdom.IsInEmpire() && !kingdom.IsEmpire())
                {
                    personalId?.SetOfficeName(kingdom.GetEmpire().GetEmpireName() + "| ");
                }
                personalId?.SetOfficeName(GetName(kingdom));
                // 君主改纯数据的国：不设原版 Kingdom.king，君主就是这条官职的任上者；即位的后续走模组自己的入口(见 KingdomRulers.Seated)
                if (KingdomRulers.DataMode(kingdom))
                {
                    KingdomRulers.Seated(kingdom, PersonView.Of(actor), before);
                    break;
                }
                kingdom.setKing(actor); 
                actor.joinCity(kingdom.capital);
                if (kingdom?.capital?._city_tile != null)
                {
                    actor.goTo(kingdom.capital._city_tile);
                }
                break;
        }
    }
    // 按人任官(2026-12-01 朝堂人物纯数据化第 7 期：纯净地图下非君主、非城主的官员是纯数据)：
    // 有实体的照 SetActor；没有实体的只任不要实体的官位(RequiresBody 为假)，官身、在任、官职编号写进按人物编号放的扩展数据
    // (PersonExtras)，生平、族谱官名、历任照实体的写法记；不搬家(同实体任中枢官)
    public void SetPerson(PersonView person)
    {
        if (person.Body != null)
        {
            SetActor(person.Body);
            return;
        }
        if (!Accepts(person)) return;
        PersonalClanIdentity personal = person.Identity;
        // 人物表条目立刻建好(族谱里添的丁这时才有人物编号，见 People.Create)：特质(officer)记在人物表上；记作任过官(死后留在表里，同实体)
        EmpireCraft.Scripts.Data.Person record = People.Track(personal) ?? People.OfIdentity(personal.id);
        if (record == null) return;
        record.served = true;
        person = PersonView.Of(personal);
        long id = person.Id;
        if (id <= 0) return;
        if (actor_id == id && GetHolder().Virtual) return;
        // 君主改纯数据的国：先记下原来在位的人(见 KingdomRulers.Seated)
        Kingdom throne = ThroneRealm;
        bool dataThrone = throne != null && KingdomRulers.DataMode(throne);
        KingdomRulers.Predecessor before = dataThrone ? KingdomRulers.Predecessor.Of(throne) : default;
        // 原任卸任
        Actor originalActor = GetActor();
        if (originalActor == null && dataThrone) originalActor = KingdomRulers.HolderOf(this).Body;
        if (dataThrone)
        {
            // 君位的原任交 KingdomRulers 卸(分主位与兼领，见 Install 里同一处)
            if (actor_id > 0 && actor_id != id) KingdomRulers.ReleaseHolder(this, false);
        }
        else if (originalActor != null && !originalActor.isRekt())
        {
            originalActor.EndOffice();
            if (originalActor.HasOfficeIdentity()) originalActor.GetIdentity().RemoveOffice();
            else RemoveActor();
        }
        else ReleaseVirtualHolder();
        // 入继：他原是别国的君主，那边的君位先走离位入口出缺(见 KingdomRulers.VacateFormer)
        if (dataThrone) KingdomRulers.VacateFormer(person, throne);
        // 本人从别的官位调来：先卸那边
        OfficeObject previous = person.CurrentOffice;
        if (previous != null && previous != this)
        {
            OfficeIdentity held = PersonExtras.Get(id)?.officeIdentity;
            if (held != null && held.GetOfficeId() == previous.OfficeID) held.RemoveOffice();
            else previous.RemoveActor();
        }
        bool isReappointment = history_officers.Contains(person.Name);
        ActorExtension.ActorExtraData data = PersonExtras.GetOrCreate(id);
        if (data.personal_identity <= 0) data.personal_identity = personal.id;
        Kingdom kingdom = person.Kingdom ?? GetOfficeKingdom();
        // 官身：科举国家的官身由科举给；没考过的(宗族、世家、新入谱的人)也给一份(同 InitialIdentity：律令制以外不掉级)
        OfficeIdentity identity = data.officeIdentity;
        if (kingdom?.GetRegime()?.GetLeaderSelectMethod() != LeaderSelectMethod.Exam || identity == null)
        {
            var fresh = new OfficeIdentity
            {
                actor_id = id,
                honoraryOfficial = 8,
                meritLevel = 10,
                peerageType = PeerageType.Civil
            };
            OfficialRankSystem.CarryOver(identity, fresh, kingdom);
            data.officeIdentity = identity = fresh;
        }
        identity.actor_id = id;
        identity.SetOfficeId(OfficeID, person);
        // 同实体"officer"特质的动作：复任去掉"officerLeave"
        person.RemoveTrait("officerLeave");
        person.AddTrait("officer");
        identity.ChangeOfficialLevel(officeType, person);
        OfficialRankSystem.OnAppointed(person, this);
        data.OfficeId = OfficeID;
        data.is_on_office = true;
        actor_id = id;
        timestamp = World.world.getCurWorldTime();
        // 城主(纯净地图)要住在本城：族谱记下的城跟着改(中枢官不搬家)
        if (is_local && meta_object is City seat && CityLeaders.DataMode(seat))
        {
            person.MoveTo(seat);
            // 历任城主(同 Install 里实体就任那一处)
            CityLeaders.NoteAccession(seat, id, person.Name);
        }
        string empireName = kingdom?.IsInEmpire() == true && kingdom.GetEmpire() != null
            ? kingdom.GetEmpire().GetEmpireName() + " | "
            : "";
        personal.SetOfficeName(empireName + GetName());
        string officeHistoryKey = isReappointment ? "personal_history_office_reappointed" : "personal_history_office_started";
        person.Note(string.Format(LM.Get(officeHistoryKey), GetName(meta_object)));
        FactionPeople.InvalidateHolders();
        // 纯数据的人即位(君主改纯数据的国)：住到都城，走即位入口
        if (dataThrone) KingdomRulers.Seated(throne, PersonView.Of(personal), before);
    }

    // 纯数据的官员卸任(纯净地图)：官身里记着这个官位的照 RemoveOffice(连带 RemoveActor)，不然直接 RemoveActor。
    // 任上的人有实体、或官位空着的不管；纯净地图下记着的人已故、查无此人的也清掉(记入历任)
    public void ReleaseVirtualHolder()
    {
        if (actor_id <= 0) return;
        PersonView holder = GetHolder();
        if (holder.Virtual)
        {
            OfficeIdentity identity = PersonExtras.Get(holder.Id)?.officeIdentity;
            if (identity != null && identity.GetOfficeId() == OfficeID) identity.RemoveOffice();
            else RemoveActor();
            return;
        }
        if (PureMapMode.Enabled && World.world?.units?.get(actor_id) == null) RemoveActor();
    }

    // 任上的人按人认(2026-12-01 朝堂人物纯数据化第 7 期：纯净地图下官员是纯数据，见 Docs/virtual-people-phase7)：
    // 有实体的照 GetActor；没有实体的按记着的人物编号认族谱人，扩展数据记着他在这个官位上才算(PersonExtras)。
    // 只读名字、判身份、显示用它；要实体才能办的事(原版城主君主)仍用 GetActor
    public PersonView GetHolder()
    {
        Actor actor = GetActor();
        if (actor != null) return PersonView.Of(actor);
        if (actor_id <= 0) return default;
        // 君主之位：幼主也是君主(GetActor 只认成年人，以前幼主在位时这里认不出)、共主兼领的君位只挂着编号，另有认法
        if (ThroneRealm != null) return KingdomRulers.HolderOf(this);
        // 先看扩展数据(一次字典查找)：多数空缺是实体死了、扩展数据已删，不必再按编号翻人物表与族谱
        ActorExtension.ActorExtraData extra = PersonExtras.Get(actor_id);
        if (extra == null || !extra.is_on_office || extra.OfficeId != OfficeID) return default;
        PersonView person = PersonView.Of(actor_id, -1L);
        return person.Virtual ? person : default;
    }

    public Actor GetActor()
    {
        var res = World.world.units.get(actor_id);
        if (res != null && res.IsWarMachine())
        {
            ClearInvalidHolder(res);
            return null;
        }
        if (res != null)
        {
            if (res.isUnitFitToRule() && res.isAdult())
            {
                return res;
            }
        }
        return null;
    }

    private Kingdom GetOfficeKingdom(Actor fallback = null)
    {
        if (meta_object is Kingdom kingdom) return kingdom;
        if (meta_object is City city) return city.kingdom;
        if (meta_object is Army army) return army._city?.kingdom;
        return fallback?.kingdom;
    }

    private void ClearInvalidHolder(Actor actor)
    {
        if (actor != null)
        {
            actor.EndOffice();
            if (actor.hasTrait("officer")) actor.removeTrait("officer");
            if (actor.hasTrait("officerLeave")) actor.removeTrait("officerLeave");
            actor.RemoveIdentity();
        }
        actor_id = -1L;
        if (is_local && meta_object is City vacated) CityPopulationSystem.LeaderLeft(vacated);
    }
    public int GetOnTime()
    {
        if (this.actor_id == -1L)
        {
            return -1;
        }
        // 纯数据的官员(纯净地图)也算在任
        if (GetActor() == null && !GetHolder().Virtual)
        {
            return -1;
        }
        return Date.getYearsSince(this.timestamp);
    }

    // 纯数据的官员离任(纯净地图)：照实体的写法记历任、生平，扩展数据里卸任；"officer" 换成 "officerLeave"、
    // 帝国里的官阶归 -1(同实体"officerLeave"特质的动作)。卸了任的人记进候补官员(见 OfficeCandidateRoster)
    private void RetireData()
    {
        ActorExtension.ActorExtraData data = PersonExtras.Get(actor_id);
        bool serving = data != null && data.is_on_office && data.OfficeId == OfficeID;
        if (!serving && !PureMapMode.Enabled) return;
        PersonView person = PersonView.Of(actor_id, -1L);
        if (person.Exists && !string.IsNullOrEmpty(person.Name)) history_officers.Add(person.Name);
        if (person.Virtual)
        {
            if (person.HasTrait("officer"))
            {
                person.RemoveTrait("officer");
                person.AddTrait("officerLeave");
                if (person.Kingdom?.IsInEmpire() == true) data?.officeIdentity?.ChangeOfficialLevel(-1, person);
            }
            person.Note(string.Format(LM.Get("personal_history_office_left"), GetName(meta_object)));
        }
        if (serving)
        {
            data.OfficeId = -1L;
            data.is_on_office = false;
        }
        if (person.Virtual) OfficeCandidateRoster.Remember(person);
        FactionPeople.InvalidateHolders();
    }

    public void RemoveActor() => Release(keepLover: false);

    // 任上的人身故(人物身故入口 PersonDeath 调)：同 RemoveActor 出缺、记历任，只是不动配偶——后宫官职卸任会断配偶，
    // 身故时人还没死透，原版 die 随后照常算丧偶(以前死时不调 RemoveActor)
    public void RemoveDeceased() => Release(keepLover: true);

    private void Release(bool keepLover)
    {
        // 君主改纯数据的国的君位不是普通官职：在位的人不因别处"卸任"(罢官、改投、搬家前卸官、按官身摘官职……)悄悄丢位——
        // 那样不记先君、不排储君、帝国不收页、不记空位间隔。别处来卸的一律改走离位入口(KingdomRulers.Vacate)；
        // KingdomRulers 自己卸的、身故的(RemoveDeceased，身故入口随后办离位)照常
        if (!keepLover && KingdomRulers.InterceptRelease(this)) return;
        // 城主离任：历任城主里这一任到此为止(原版 removeLeader 记的，纯净地图下由这里记)
        if (actor_id > 0 && is_local && meta_object is City left) CityLeaders.NoteDeparture(left);
        Actor actor = World.world.units.get(actor_id);
        if (actor == null && actor_id > 0) RetireData();
        if (actor!=null)
        {
            if (actor.hasTrait("officer"))
            {
                actor.addTrait("officerLeave");
            }
            history_officers.Add(actor.data.name);
            PersonalClanIdentity personalIdentity = actor.GetPersonalIdentity();
            if (personalIdentity != null && !personalIdentity.death_history_recorded && actor.isAlive() && !actor.isRekt())
            {
                actor.RecordPersonalHistory(string.Format(LM.Get("personal_history_office_left"), GetName(meta_object)));
            }
            actor.EndOffice();
            if (!keepLover && officeType is > 13 and <= 22)
            {
                actor.lover = null;
            }
        }


        actor_id = -1L;
        if (is_local && meta_object is City vacated) CityPopulationSystem.LeaderLeft(vacated);
    }
}

public class CenterOffice
{
    public List<long> CoreOffices { get; set; } = new List<long>();
    public List<long> Divisions { get; set; } = new List<long>();
    public List<long> Harems { get; set; } = new List<long>();
    // 重建中央官署。同一种官职(类型号相同)沿用原来的官职对象，在任的人、任期、历任都留着；新设的官职空着等补，
    // 撤掉的官职连人一起卸任。以前每次重建都整套删掉换成空缺：征服王朝成员国政体一变(每年制度同步)、读档、
    // 存档前的帝国更新都会重建，中枢官职常年没人，存档里看到的整个朝廷都是空的
    public void Init(Kingdom pKingdom)
    {
        Regime pRegime = pKingdom.GetRegime();
        // 共和国的核心国：中央机构按执政理念成套(见 RepublicSystem / IdeologyBureaus.json)
        // 华夏律令制在秦汉阶段设三公九卿(见 CourtSystem.Dynasty)
        BureauConfig bureau = RepublicSystem.GetBureauOverride(pKingdom, pRegime.bureau_config) ??
                              CourtSystem.GetBureauOverride(pKingdom, pRegime.bureau_config) ?? pRegime.bureau_config;
        Rebuild(CoreOffices, bureau.cores, pKingdom);
        Rebuild(Divisions, bureau.division, pKingdom);
        Rebuild(Harems, bureau.harems, pKingdom);
        SyncFactionRatios(pKingdom);
    }

    private static void Rebuild(List<long> ids, List<BureauSetting> configs, Kingdom pKingdom)
    {
        var pool = new List<OfficeObject>();
        foreach (long id in ids)
            if (OfficeManager.Offices.TryGetValue(id, out OfficeObject old) && old != null && !pool.Contains(old)) pool.Add(old);
        var kept = new HashSet<long>();
        ids.Clear();
        RegimeType regimeType = pKingdom.GetRegime().type;
        foreach (BureauSetting config in configs ?? new List<BureauSetting>())
        {
            OfficeObject o = pool.FirstOrDefault(old => old.officeType == config.type);
            if (o != null)
            {
                pool.Remove(o);
                o.ApplyConfig(config);
            }
            else
            {
                o = new OfficeObject();
                // 下面自己取 id 登记；这里再登记一次的话，第一个 id 没人记得，永远留在官职表里
                o.InitialOffice(config, isNew: false);
                o.OfficeID = OverallHelperFunc.IdGenerator.NextId();
                o.actor_id = -1L;
                o.history_officers.Clear();
                OfficeManager.Offices.Add(o.OfficeID, o);
            }
            o.regimeType = regimeType;
            o.meta_object = pKingdom;
            o.is_local = false;
            o.select_from_local = false;
            ids.Add(o.OfficeID);
            kept.Add(o.OfficeID);
        }
        foreach (OfficeObject stale in pool)
            if (!kept.Contains(stale.OfficeID)) OfficeManager.RemoveAndRetire(stale.OfficeID);
    }

    // 派系占比挂回核心国现在的派系：读档时占比表的键只是记着编号的占位派系(见 FactionRatioConverter)，
    // 要按编号对回政体里真正的派系；成员国不设中央派系。以前每次存读档都整套重建官署、顺带在这里对一次，
    // 官署完好不重建以后(见 Empire.TryRepairState)也要照对，否则读档后核心国各派占比都按 0 算
    public void SyncFactionRatios(Kingdom pKingdom)
    {
        if (pKingdom == null || !pKingdom.IsEmpire()) return;
        var empire = pKingdom.GetEmpire();
        empire?.kingdoms_list.ForEach(k =>
        {
            if (k == null || k.isRekt()) return;
            if (k == empire.CoreKingdom)
                k.ReconcileFactionRatios(pKingdom.GetRegime()?.GetPlayerFactions());
            else
                k.GetOrCreate().FactionRatio?.Clear();
        });
    }

    public void SyncMetaObject(Kingdom pkingdom)
    {
        foreach (var office_id in CoreOffices)
        {
            OfficeObject office = OfficeManager.Offices.TryGetValue(office_id, out OfficeObject o)? o: null;
            if (office != null)
            {
                office.meta_object = pkingdom;
                office.is_local = false;
            }
        }
        foreach (var office_id in Divisions)
        {
            OfficeObject office = OfficeManager.Offices.TryGetValue(office_id, out OfficeObject o)? o: null;
            if (office != null)
            {
                office.meta_object = pkingdom;
                office.is_local = false;
            }
        }
        // 后宫也要挂回核心国：meta_object 不进存档，读档后不挂回的话选妃(TryGetHarem)取 meta_object 时是空的。
        // 以前读档时整套中央官署都重建一遍，后宫跟着新建，没露出来
        foreach (var office_id in Harems ?? new List<long>())
        {
            OfficeObject office = OfficeManager.Offices.TryGetValue(office_id, out OfficeObject o)? o: null;
            if (office != null)
            {
                office.meta_object = pkingdom;
                office.is_local = false;
            }
        }
    }

    // 官署完好：登记的官职都还在官职表里、按核心国现在的政体设立，而且不是一个官职都没有。
    // 完好的不必重建(重建会把在任者全部撤掉，见 Empire.TryRepairState)
    public bool IsIntact(Kingdom core)
    {
        RegimeType? type = core?.GetRegime()?.type;
        if (type == null || CoreOffices == null || Divisions == null || Harems == null) return false;
        int count = 0;
        foreach (long id in CoreOffices.Concat(Divisions).Concat(Harems))
        {
            if (!OfficeManager.Offices.TryGetValue(id, out OfficeObject office) || office == null ||
                office.regimeType != type) return false;
            count++;
        }
        return count > 0;
    }

    public List<Actor> GetAllOfficers(Empire empire)
    {
        List<Actor> officers = new List<Actor>();
        foreach (Kingdom kingdom in empire.kingdoms_list)
        {
            officers.AddRange(kingdom.units.ToList().FindAll(a => a.hasTrait("officer")));
        }

        return officers;
    }

    // 考评名单(按人，2026-12-01 第 7 期)：地图上挂着官员特质的人(同 GetAllOfficers)，加上官职表里任上的纯数据官员
    public List<PersonView> GetAllHolders(Empire empire)
    {
        var holders = new List<PersonView>();
        var seen = new HashSet<long>();
        foreach (Actor actor in GetAllOfficers(empire))
        {
            PersonView person = PersonView.Of(actor);
            if (person.Exists && seen.Add(person.Id)) holders.Add(person);
        }
        foreach (OfficeObject office in GetAllOffices(empire))
        {
            PersonView holder = office?.GetHolder() ?? default;
            if (holder.Virtual && seen.Add(holder.Id)) holders.Add(holder);
        }
        return holders;
    }

    public List<OfficeObject> GetAllOffices(Empire empire)
    {
        List<OfficeObject> offices = new List<OfficeObject>();
        foreach (Kingdom kingdom in empire.kingdoms_list)
        {
            if (kingdom.GetOffice() != null)
            {
                offices.Add(kingdom.GetOffice());
            }
        }

        foreach (var city in empire.AllCities())
        {
            if (city.GetOffice() != null)
            {
                offices.Add(city.GetOffice());
            }
        }

        foreach (var coo in empire.data.centerOffice.CoreOffices)
        {
            var officeObject = OfficeManager.Offices.TryGetValue(coo, out OfficeObject o) ? o : null;
            if (officeObject != null)
            {
                offices.Add(officeObject);
            }
        }

        foreach (var dio in empire.data.centerOffice.Divisions)
        {
            var officeObject = OfficeManager.Offices.TryGetValue(dio, out OfficeObject o) ? o : null;
            if (officeObject != null)
            {
                offices.Add(officeObject);
            }
        }

        foreach (var dio in empire.data.centerOffice.Harems)
        {
            var officeObject = OfficeManager.Offices.TryGetValue(dio, out OfficeObject o) ? o : null;
            if (officeObject != null)
            {
                offices.Add(officeObject);
            }
        }
        return offices;
    }
}

// 纯数据官员的读写(2026-12-01 朝堂人物纯数据化第 7 期：纯净地图下非君主、非城主的官员没有实体)。
// 有实体的人一律照实体的老写法；没有实体的按人物视图(族谱、人物表)与按人物编号放的扩展数据(PersonExtras)
public static class OfficePeople
{
    // 从城的背景人口记一位新人入谱(不生成实体，见 PersonRecruit)，人物表条目立刻建好：才干按所在城补上(见 People.FillStats，
    // 取样不算君主城主)，intelligence 给定的(科举按考分)照用。group：要从哪组背景人口出(科举照考生那组，见 ExamSystem)
    public static PersonView Recruit(City city, PersonRecruit.Kind kind, int intelligence = -1,
        EmpireCraft.Scripts.Data.PopGroup group = null)
    {
        PersonalClanIdentity identity = PersonRecruit.Record(city, kind, group);
        if (identity == null) return default;
        EmpireCraft.Scripts.Data.Person record = People.Track(identity);
        if (record != null)
        {
            if (record.city <= 0) record.city = city.data.id;
            People.FillStats(record, city);
            if (intelligence >= 0) record.intelligence = intelligence;
        }
        PersonView person = PersonView.Of(identity);
        OfficeCandidateRoster.Remember(person);
        return person;
    }

    // 权能(同 OverallHelperFunc.CalcPower，按人物才干)：没有实体的没有原版等级，按一级算
    public static EmpireAddition CalcPower(PersonView officer, OfficerPowerType type, Empire empire)
    {
        if (officer.Body != null || !officer.Exists) return officer.Body.CalcPower(type, empire);
        var additions = new EmpireAddition();
        int stewardship = officer.Stat("stewardship"), intelligence = officer.Stat("intelligence");
        switch (type)
        {
            case OfficerPowerType.审核:
                FixedFaction faction = FactionPeople.FactionOf(officer);
                FixedFaction dominate = empire?.CoreKingdom?.GetRegime()?.GetDominateFaction();
                // 同实体(IsSameFactionWithEmpire)：派系与主导派系相同(都没有也算)×2，没有派系 ×1，别的派系 ×-1
                additions.addition[type] = faction == dominate ? intelligence * 2 : faction == null ? intelligence : -intelligence;
                break;
            case OfficerPowerType.军事:
                additions.addition[type] = officer.Stat("warfare");
                break;
            case OfficerPowerType.建设:
            case OfficerPowerType.礼仪:
            case OfficerPowerType.财政:
            case OfficerPowerType.人事:
                additions.addition[type] = stewardship;
                break;
            case OfficerPowerType.教育:
            case OfficerPowerType.天子智教:
            case OfficerPowerType.宗教:
                additions.addition[type] = intelligence;
                break;
            case OfficerPowerType.天子护理:
            case OfficerPowerType.天子政教:
                additions.addition[type] = DataLevel * 5;
                break;
            case OfficerPowerType.生育:
                long emperorIdentity = empire == null ? -1L : empire.EmperorPerson.Identity?.id ?? -1L;
                additions.addition[type] = officer.Identity == null || emperorIdentity <= 0 ? 0
                    : KinRoster.Children(officer.Identity).Count(child => child.father == emperorIdentity || child.mother == emperorIdentity);
                break;
        }
        return additions;
    }

    private const int DataLevel = 1;

    // 科名高低：进士 3、贡士 2、举人 1
    public static int ExamRank(PersonView person) =>
        person.HasTrait("jingshi") ? 3 : person.HasTrait("gongshi") ? 2 : person.HasTrait("juren") ? 1 : 0;

    // 中举、会试中式的考生补一份官身(同 ExamSystem 给实体的那份)
    public static OfficeIdentity EnsureIdentity(PersonView person)
    {
        if (person.Body != null)
        {
            OfficeIdentity own = person.Body.GetIdentity();
            if (own != null) return own;
            own = new OfficeIdentity { actor_id = person.Body.getID() };
            person.Body.SetIdentity(own, true);
            return own;
        }
        // 族谱里添的丁先建人物表条目，才有人物编号(见 People.Create)
        if (person.Identity != null && person.Record == null && People.Track(person.Identity) != null) person = PersonView.Of(person.Identity);
        if (person.Id <= 0) return null;
        ActorExtension.ActorExtraData data = PersonExtras.GetOrCreate(person.Id);
        if (data.personal_identity <= 0 && person.Identity != null) data.personal_identity = person.Identity.id;
        return data.officeIdentity ??= new OfficeIdentity
        {
            actor_id = person.Id,
            honoraryOfficial = 8,
            meritLevel = 10,
            peerageType = PeerageType.Civil
        };
    }

    // 年终考评的等第(同 actor.AddOfficeExamLevel：记最近四次，再按政绩定官阶)
    public static void AddExamLevel(PersonView person, EmpireExamLevel level)
    {
        if (person.Body != null)
        {
            person.Body.AddOfficeExamLevel(level);
            return;
        }
        OfficeIdentity identity = person.GetIdentity();
        if (identity == null) return;
        identity.empireExamLevels ??= new List<EmpireExamLevel>();
        identity.empireExamLevels.Add(level);
        if (identity.empireExamLevels.Count > 4) identity.empireExamLevels.RemoveAt(0);
        JudgeOfficeLevel(person, identity);
    }

    // 同 actor.JudgeOfficeLevel：律令制走政绩阶梯(定档时名望 +5)，别的政体只升不降
    private static void JudgeOfficeLevel(PersonView person, OfficeIdentity identity)
    {
        Kingdom kingdom = person.Kingdom;
        if (kingdom?.GetRegime()?.type != RegimeType.LvLing || !OfficialRankSystem.UsesPerformanceLadder(kingdom))
        {
            OfficialRankSystem.OnPerformance(person);
            return;
        }
        double p = identity.TotalPerformance;
        int direct = p > 1600 ? 0 : p > 1300 ? 1 : p > 1000 ? 2 : 5 - (int)Math.Floor(5 * p / 1000.0f) + 3;
        identity.honoraryOfficial = direct;
        person.AddRenown(5);
    }
}
