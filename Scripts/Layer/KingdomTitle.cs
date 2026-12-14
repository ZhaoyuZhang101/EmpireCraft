using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.General.UI.Tab;
using NeoModLoader.services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Assertions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.Layer;
public class KingdomTitle : MetaObject<KingdomTitleData>
{
    public const string JurisdictionHolder = "holder";
    public const string JurisdictionAdministration = "administration";
    public BannerAsset BannerAsset;
    public HashSet<City> city_list_hash = new HashSet<City>();
    public List<City> city_list = new List<City>();
    public Vector3 last_center;
    public Vector3 title_center;
    private readonly List<TileZone> _zoneScratch = new();
    private readonly List<City> _needRemoveCitiesBuffer = new();
    public City title_capital;
    public Kingdom control_kingdom;
    public Kingdom main_kingdom;

    public ColorAsset kingdomColor => getColor();
    public override MetaType meta_type => MetaTypeExtension.KingdomTitle;

    // 主人按人记(2026-12-02 头衔按人，见 TitleHolders)：
    //   · owner 是主人眼下的实体。纯数据君主启用的世界里，主人并回人口成了没有实体的人头衔还是他的(data.owner_identity 记族谱身份)，
    //     这时 owner 为空；他再落成(换了编号)时当场接回。要问"是谁的"用 OwnerPerson()/TitleHolders.Owns；
    //   · 赋空 = 这块头衔没有主人了(按人记的一并清掉)；只是实体没了、人还在的走 DropBody；
    //   · 没启用纯数据君主的世界里只认实体，同以前
    private Actor _ownerBody;
    public Actor owner
    {
        get
        {
            Actor body = _ownerBody;
            if (!KingdomRulers.Active) return body;
            if (body?.data != null && !body.isRekt()) return body;
            return TitleHolders.Reattach(this) ?? body;
        }
        set
        {
            _ownerBody = value;
            if (data != null)
            {
                data.owner = value?.data?.id ?? -1L;
                data.owner_identity = value?.data == null ? -1L : value.GetPersonalIdentity()?.id ?? -1L;
            }
            TitleHolders.Touch();
        }
    }

    // 记着的实体(不接回、不查人；已销毁的也原样返回)
    internal Actor OwnerBodyRaw => _ownerBody;

    // 主人这个人(有没有实体都认；纯数据君主之国名下的头衔没有另记主人的算国君的)。没有主人为 default
    public PersonView OwnerPerson() => TitleHolders.Owner(this);

    // 按人记主人(没有实体的人；有实体的直接赋 owner)
    internal void SetOwnerIdentity(PersonalClanIdentity identity)
    {
        _ownerBody = null;
        if (data != null)
        {
            data.owner = identity != null && identity.actor_id > 0 ? identity.actor_id : -1L;
            data.owner_identity = identity?.id ?? -1L;
        }
        TitleHolders.Touch();
    }

    // 主人的实体没了(并回人口)、人还在：只放开实体，头衔还按族谱身份记在他名下
    internal void DropBody()
    {
        Actor body = _ownerBody;
        if (body?.data != null && data != null)
        {
            PersonalClanIdentity identity = body.GetPersonalIdentity();
            // 并回途中族谱身份已从实体上摘下(先 TryVirtualize 再放头衔)：没记过的照单位编号找回(并回不换编号，族谱仍记着它)
            if (identity == null && data.owner_identity <= 0) identity = PersonRef.Person(body.data.id, -1L);
            if (identity != null) data.owner_identity = identity.id;
        }
        _ownerBody = null;
        TitleHolders.Touch();
    }

    // 落成的主人接回(不动按人记的那份)
    internal void AttachBody(Actor body)
    {
        _ownerBody = body;
        if (data != null && body?.data != null) data.owner = body.data.id;
    }

    public void SetOwner(Actor pActor)
    {
        // 纯数据君主的实体并回人口时各处照旧"放掉头衔"(SetOwner(null))：并回不是失主，人还在位，头衔仍记在他名下
        if (pActor == null && TitleHolders.KeepsOnFold(this))
        {
            DropBody();
            return;
        }
        owner?.removeTitle(this);
        owner = pActor;
    }
    public int GetTitleBeenControlledYear()
    {
        if (this.data == null) return 0;
        if (this.data.timestamp_been_controlled <= 0) return 0;
        return Date.getYearsSince(this.data.timestamp_been_controlled);
    }
    public void newKingdomTitle(City city)
    {
        if (city == null || city.isRekt() || city.kingdom == null || city.kingdom.isRekt()) return;
        // 国君空缺时开创者留空、物种取这个国家的开国物种
        // 开创者按人记(没有实体的国君也记得上，见 KingdomRulers)
        PersonView king = city.kingdom.RulerPerson();
        this.title_capital = city;
        this.data.founder_actor_id = king.Exists ? king.Id : -1L;
        this.data.founder_actor_name = king.Exists ? king.Name : "";
        this.data.created_time = World.world.getCurWorldTime();
        this.data.banner_icon_id = city.kingdom.data.banner_icon_id;
        this.data.banner_background_id = city.kingdom.data.banner_background_id;
        this.data.founder_kingdom_id = city.kingdom.id;
        this.data.founder_kingdom_name = city.kingdom.data.name;
        this.data.timestamp_established_time = World.world.getCurWorldTime();
        this.data.jurisdiction_history = new List<KingdomTitleJurisdictionRecord>();
        this.owner = null;
        string kingdomName = city.SelectKingdomName();
        data.province_name = title_capital.GetCityName();
        // 属地借国名的不带"某属"名号(见 ColonySystem.SovereignName)
        this.data.name = !string.IsNullOrEmpty(kingdomName) ? kingdomName : EmpireCraft.Scripts.GeneralSystems.ColonySystem.SovereignName(city.kingdom);
        // 城里没有古国名、借了所属国的名字：那国是道、省这类行政区，或本来就叫城名的，这个法理名就是地名
        this.data.place_name = string.IsNullOrEmpty(kingdomName) && RealmNamingSystem.IsPlaceName(this.data.name);
        this.addCity(city);
        data.original_actor_asset = king.Body?.asset?.id ?? city.kingdom.data.original_actor_asset;
        CultureService.InitializeTitleCulture(this);
        recalculate();
        generateColor();
        LogService.LogInfo("创建头衔成功");
        preserveAlive();
    }

    public bool HasOwner()
    {
        // 主人没有实体(纯数据君主)也算有主
        if (KingdomRulers.Active) return OwnerPerson().Alive;
        return owner != null && !owner.isRekt();
    }

    public void RecordJurisdiction(Kingdom kingdom, string relation)
    {
        if (data == null || kingdom == null || kingdom.isRekt() || string.IsNullOrWhiteSpace(relation)) return;
        data.jurisdiction_history ??= new List<KingdomTitleJurisdictionRecord>();
        double now = World.world.getCurWorldTime();
        KingdomTitleJurisdictionRecord current = data.jurisdiction_history.LastOrDefault(record =>
            record != null && record.end_time < 0);
        if (current != null && current.kingdom_id == kingdom.id && current.relation == relation)
        {
            current.kingdom_name = kingdom.data?.name ?? current.kingdom_name;
            return;
        }
        foreach (KingdomTitleJurisdictionRecord record in data.jurisdiction_history.Where(record =>
                     record != null && record.end_time < 0))
        {
            record.end_time = now;
        }
        data.jurisdiction_history.Add(new KingdomTitleJurisdictionRecord
        {
            kingdom_id = kingdom.id,
            kingdom_name = kingdom.data?.name ?? "",
            relation = relation,
            start_time = now,
            end_time = -1L
        });
    }

    public void EndJurisdiction(Kingdom kingdom, string relation)
    {
        if (data?.jurisdiction_history == null || kingdom == null) return;
        double now = World.world.getCurWorldTime();
        foreach (KingdomTitleJurisdictionRecord record in data.jurisdiction_history.Where(record =>
                     record != null && record.end_time < 0 && record.kingdom_id == kingdom.id &&
                     record.relation == relation))
        {
            record.end_time = now;
        }
    }

    public override ColorAsset getColor()
    {
        // 王国法理用自己那套设色、接壤的不同色(见 DeJureMap)，不再与国家同一个色库
        ColorAsset own = DeJureMap.TitleColor(this);
        if (own != null) return own;
        if (_cached_color == null)
        {
            _cached_color = getColorLibrary().list[data.color_id];
        }

        return _cached_color;
    }

    public Sprite getElementIcon()
    {
        ActorAsset actorAsset = getActorAsset();
        if (actorAsset == null) return null;
        try
        {
            return AssetManager.kingdom_banners_library.getSpriteIcon(data.banner_icon_id, actorAsset.banner_id);
        }
        catch (ArgumentOutOfRangeException)
        {
            data.banner_icon_id = 0;
            try
            {
                return AssetManager.kingdom_banners_library.getSpriteIcon(0, actorAsset.banner_id);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }
    }
    
    public Sprite getElementBackground()
    {
        ActorAsset actorAsset = getActorAsset();
        if (actorAsset == null) return null;
        try
        {
            return AssetManager.kingdom_banners_library.getSpriteBackground(data.banner_background_id, actorAsset.banner_id);
        }
        catch (ArgumentOutOfRangeException)
        {
            data.banner_background_id = 0;
            try
            {
                return AssetManager.kingdom_banners_library.getSpriteBackground(0, actorAsset.banner_id);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }
    }
    public int countPopulation()
    {
        int res = 0;
        foreach(City city in city_list_hash)
        {
            res += city.getPopulationPeople();
        }
        return res;
    }

    public int countWarriors()
    {
        int res = 0;
        foreach (City city in city_list_hash)
        {
            res += city.getMaxWarriors();
        }
        return res;
    }


    public override ActorAsset getActorAsset()
    {
        return getFounderSpecies();
    }

    public override int countUnits()
    {
        var num = 0;
        foreach (var city in city_list)
        {
            num+=city.getUnits().Count();
        }
        return num;
    }
    public override void generateColor()
    {
        ActorAsset actorAsset = getActorAsset();
        if (actorAsset == null)
        {
            data.setColorID(0);
            return;
        }
        int nextColorIndex = getColorLibrary().getNextColorIndex(actorAsset);
        data.setColorID(nextColorIndex);
    }

    public ActorAsset getFounderSpecies()
    {
        if (!string.IsNullOrWhiteSpace(data?.original_actor_asset))
        {
            ActorAsset storedAsset = AssetManager.actor_library.get(data.original_actor_asset);
            if (storedAsset != null) return storedAsset;
        }

        ActorAsset recoveredAsset = title_capital?.kingdom?.king?.asset ??
                                    city_list.FirstOrDefault(city => city?.kingdom?.king?.asset != null)?.kingdom.king.asset ??
                                    // 君主没有实体的国(见 KingdomRulers)：照国家的物种
                                    title_capital?.kingdom?.getActorAsset();
        if (recoveredAsset != null && data != null) data.original_actor_asset = recoveredAsset.id;
        return recoveredAsset;
    }


    public int countZones()
    {
        int tResult = 0;
        List<City> tCities = this.city_list;
        for (int i = 0; i < tCities.Count; i++)
        {
            City tCity = tCities[i];
            tResult += tCity.countZones();
        }
        return tResult;
    }

    public override ColorLibrary getColorLibrary()
    {
        return AssetManager.kingdom_colors_library;
    }
    public Vector3 GetCenter()
    {
        if (!this._units_dirty)
            return this.last_center;

        if (this.countZones() <= 0)
        {
            this.title_center = Globals.POINT_IN_VOID_2;
            return this.title_center;
        }
        float num = 0f;
        float num2 = 0f;
        float num3 = float.MaxValue;
        TileZone tileZone = null;
        var zones = this.allZones();
        for (int i = 0; i < zones.Count; i++)
        {
            TileZone tileZone2 = zones[i];
            num += tileZone2.centerTile.posV3.x;
            num2 += tileZone2.centerTile.posV3.y;
        }
        this.title_center.x = num / (float)zones.Count;
        this.title_center.y = num2 / (float)zones.Count;
        for (int j = 0; j < zones.Count; j++)
        {
            TileZone tileZone3 = zones[j];
            float num4 = Toolbox.SquaredDist((float)tileZone3.centerTile.x, (float)tileZone3.centerTile.y, this.title_center.x, this.title_center.y);
            if (num4 < num3)
            {
                tileZone = tileZone3;
                num3 = num4;
            }
        }
        this.title_center.x = tileZone.centerTile.posV3.x;
        this.title_center.y = tileZone.centerTile.posV3.y + 2f;
        this.last_center = this.title_center;
        this._units_dirty = false;
        return this.last_center;
    }

    public bool isBeenControlled()
    {
        Kingdom kingdom = null;
        foreach (City c in city_list)
        {
            if (c.isAlive()&&!c.isNeutral())
            {
                if (kingdom == null)
                {
                    kingdom = c.kingdom;
                }else
                {
                    if(c.kingdom != kingdom)
                    {
                        this.data.timestamp_been_controlled = -1L;
                        return false;
                    }
                    else
                    {
                        kingdom = c.kingdom;
                    }
                }
            }
        }
        if (control_kingdom!=kingdom)
        {
            data.timestamp_been_controlled = World.world.getCurWorldTime();
            control_kingdom = kingdom;
        }
        return true;
    }

    public override void save()
    {
        if (this.data == null) return;
        if (this.city_list_hash == null || this.city_list_hash.Count == 0)
        {
            this.data.cities ??= new List<long>();
            return;
        }

        this.data.cities = new List<long>();
        foreach (City city in city_list_hash)
        {
            if (city == null || city.isRekt())
            {
                continue;
            }

            this.data.cities.Add(city.data.id);
        }
        if (this.title_capital != null && !this.title_capital.isRekt())
        {
            this.data.title_capital = this.title_capital.data.id;
        }
        try
        {
            Actor body = _ownerBody;
            if (body?.data != null && !body.isRekt())
            {
                this.data.owner = body.data.id;
                // 族谱身份可能是当上主人以后才有的：存档时补记
                PersonalClanIdentity identity = body.GetPersonalIdentity();
                if (identity != null) this.data.owner_identity = identity.id;
            }
            else if (!KingdomRulers.Active || this.data.owner_identity <= 0)
            {
                this.data.owner = -1L;
            }
        }
        catch
        {
            this.data.owner = -1L;
        }
        if (main_kingdom!=null)
        {
            if (main_kingdom.data == null)
            {
                main_kingdom = null;
                this.data.main_kingdom = -1L;
            } else
            {
                this.data.main_kingdom = main_kingdom.data.id;
            }

        }
        else
        {
            this.data.main_kingdom = -1L;
        }

    }

    public List<TileZone> allZones()
    {
        List<TileZone> zones= new List<TileZone>();
        foreach(City city in  city_list_hash)
        {
            foreach (TileZone tz in city.zones) 
            {
                zones.Add(tz);
            }
        }
        return zones;
    }

    public void addCity(City city)
    {
        if (city == null) return;
        if (city.hasTitle())
        {
            KingdomTitle oldTitle = city.GetTitle();
            // 本来就在这块法理里的不摘：以前照摘，只有一座城的法理一摘就空、当场解散，城成了无主
            if (oldTitle != this)
            {
                oldTitle.removeCity(city);
                oldTitle.ReplaceSeat(city);
            }
        }
        city.SetTitle(this);
        city_list_hash.Add(city);
        CultureService.InitializeCityCulture(city);
        // 法理都城没记核心(换过都城、读旧档)时按法理记录找，免得新并进来的城成了无主(见 EmpireCoreManager.ReconcileCityCores)
        EmpireCore core = this.title_capital?.GetEmpireCore();
        if (core == null || !EmpireCoreManager.ContainsTitle(core, this)) core = EmpireCoreManager.LawfulCoreOf(this);
        if (core != null)
        {
            city.SetEmpireCore(core);
        }
        recalculate();
    }

    // byPlayer：玩家用权能把城市从法理上摘下。冻结法理只防止城市毁灭、战乱让法理自然消失；
    // 玩家亲手摘掉最后一座城时照样解散，否则会留下没有城市的"幽灵法理"
    public void removeCity(City city, bool byPlayer = false)
    {
        EmpireCore core = this.title_capital?.GetEmpireCore();
        city.RemoveTitle();
        this.city_list_hash.Remove(city);
        if (core != null && city.GetEmpireCoreID() == core.id)
        {
            city.SetEmpireCore(null);
        }
        this.recalculate();
        if (byPlayer) ReplaceSeat(city);
        if (this.city_list_hash.Count <= 0 && (byPlayer || !ModClass.KINGDOM_TITLE_FREEZE))
        {
            ModClass.KINGDOM_TITLE_MANAGER.dissolveTitle(this);
        }
    }

    // 首府划走了就换一座。平时由 checkActive 换，它暂停时不走
    private void ReplaceSeat(City lost)
    {
        if (title_capital == lost && city_list.Count > 0) title_capital = city_list[0];
    }

    public override bool isReadyForRemoval()
    {
        return false;
    }
    // Token: 0x06001124 RID: 4388 RVA: 0x000C7748 File Offset: 0x000C5948
    public bool checkActive()
    {
        bool tChanged = false;
        if (this.data == null)
        {
            return false;
        }
        this.city_list_hash ??= new HashSet<City>();
        this.city_list ??= new List<City>();
        bool hasNullCity = false;
        for (int i = 0; i < this.city_list.Count; i++)
        {
            if (this.city_list[i] == null)
            {
                hasNullCity = true;
                break;
            }
        }

        if (this.city_list.Count != this.city_list_hash.Count || hasNullCity)
        {
            this.recalculate();
        }
        List<City> cities = this.city_list;
        if (cities.Count <= 0)
        {
            return this.data.cities != null && this.data.cities.Count > 0;
        }
        _needRemoveCitiesBuffer.Clear();
        foreach (City city in cities) 
        {
            if (city == null || city.isRekt() || !city.isAlive())
            {
                _needRemoveCitiesBuffer.Add(city);
                tChanged = true;
            }
        }
        foreach (City city in _needRemoveCitiesBuffer)
        {
            if (city != null && !city.isRekt())
            {
                city.RemoveTitle();
            }
            this.city_list_hash.Remove(city);
            this.city_list.Remove(city);
        }
        _needRemoveCitiesBuffer.Clear();
        if (city_list.Count > 0)
        {
            if (this.title_capital == null || this.title_capital.isRekt() || !this.city_list_hash.Contains(this.title_capital))
            {
                this.title_capital = city_list.First();
                tChanged = true;
            }
        }
        if (_ownerBody != null && _ownerBody.isRekt())
        {
            // 实体没了：没启用纯数据君主的同以前当场失主；启用了的看人还在不在世(并回人口的还是主人)
            if (KingdomRulers.Active && TitleHolders.ExplicitOwnerAlive(this)) DropBody();
            else this.owner = null;
            tChanged = true;
        }
        if (this.main_kingdom != null && (this.main_kingdom.isRekt() || this.main_kingdom.GetMainTitle() != this))
        {
            this.main_kingdom = null;
            tChanged = true;
        }
        if (this.title_capital != null && !this.title_capital.isRekt())
        {
            if (string.IsNullOrWhiteSpace(this.data.province_name))
            {
                this.data.province_name = this.title_capital.GetCityName();
                tChanged = true;
            }

            if (string.IsNullOrWhiteSpace(this.data.name))
            {
                var titleName = this.title_capital.SelectKingdomName();
                if (string.IsNullOrWhiteSpace(titleName))
                {
                    titleName = EmpireCraft.Scripts.GeneralSystems.ColonySystem.SovereignName(this.title_capital.kingdom);
                }
                if (string.IsNullOrWhiteSpace(titleName))
                {
                    titleName = this.title_capital.GetCityName();
                }
                this.data.name = titleName ?? "";
                this.data.place_name = !this.title_capital.HasKingdomName() && RealmNamingSystem.IsPlaceName(this.data.name);
                tChanged = true;
            }
        }
        if (tChanged)
        {
            this.recalculate();
        } 
        return this.city_list.Count >= 1 || (this.data.cities != null && this.data.cities.Count > 0);
    }
    public void recalculate()
    {
        this.city_list.Clear();
        this.city_list.AddRange(city_list_hash);
    }


    public override void Dispose()
    {
        clearListUnits();
        this.city_list.Clear();
        this.city_list_hash.Clear();
        this.title_capital = null;
        this.owner = null;
    }

    public void Dissolve()
    {
        foreach (var kingdom in World.world.kingdoms)
        {
            if (kingdom.GetMainTitle() == this)
            {
                kingdom.RemoveMainTitle();
            }
        }
        foreach (var unit in World.world.units)
        {
            unit.removeTitle(this);
        }
        foreach (City city in city_list_hash)
        {
            city.RemoveTitle();
        }
    }

    public override IEnumerable<City> getCities()
    {
        return city_list;
    }

    public override void loadData(KingdomTitleData pData)
    {
        base.loadData(pData);
        this.city_list_hash.Clear();
        this.city_list.Clear();
        pData.cities ??= new List<long>();
        foreach (long city_id in pData.cities)
        {
            City city = World.world.cities.get(city_id);
            if (city == null || city.isRekt())
            {
                continue;
            }

            this.city_list_hash.Add(city);
            city.SetTitle(this);
        }
        this.title_capital = World.world.cities.get(this.data.title_capital);
        if ((this.title_capital == null || this.title_capital.isRekt() || !this.city_list_hash.Contains(this.title_capital)) && this.city_list_hash.Count > 0)
        {
            this.title_capital = this.city_list_hash.First();
            this.data.title_capital = this.title_capital.id;
        }
        this.city_list.AddRange(this.city_list_hash);
        // 读档：只挂实体，按人记的那份(owner_identity)照存档的留着(这时扩展数据、族谱不一定读完，不去查)
        this._ownerBody = this.data.owner == -1L? null:World.world.units.get(this.data.owner);
        this.main_kingdom = this.data.main_kingdom == -1L ? null : World.world.kingdoms.get(this.data.main_kingdom);
        pData.jurisdiction_history ??= new List<KingdomTitleJurisdictionRecord>();
        if (string.IsNullOrWhiteSpace(this.data.original_actor_asset) && this.title_capital != null)
        {
            this.data.original_actor_asset = this.title_capital.kingdom?.king?.asset?.id ?? this.title_capital.kingdom?.asset?.id ?? this.title_capital.getSpecies();
        }
        if(string.IsNullOrEmpty(pData.province_name) && title_capital != null)
        {
            pData.province_name = title_capital.GetCityName();
        } 
    }
}
