using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 人物视图(2026-12-01，朝堂人物纯数据化第 2 期；方案见 Docs/virtual-people-phase2-2026-12-01.md)：
// 一个人，不管地图上有没有实体都这样读写——
//   · 有实体：读写实体(当下最新；人物表下一轮同步跟上)；
//   · 没有实体(虚拟族人、故人)：读人物表与族谱；写记进族谱与人物表——名望(虚拟名望按年衰减，见 VirtualGenealogySystem.VirtualRenown)、
//     钱包(族谱里的 wallet_reserve)、特质、名字、所在城、生平。
// 官职、君位、谋划这些要把人交给原版的地方仍要实体(第 3~5 期)。年结(志向、恩怨、名望年入、记功)仍只管地图上的人(第 7 期再放开)
public readonly struct PersonView
{
    public readonly Actor Body;
    public readonly PersonalClanIdentity Identity;
    public readonly Person Record;

    private PersonView(Actor body, PersonalClanIdentity identity, Person record)
    {
        Body = body;
        Identity = identity;
        Record = record;
    }

    private static Actor Live(Actor actor) =>
        actor?.data != null && !actor.isRekt() && actor.isAlive() ? actor : null;

    public static PersonView Of(Actor actor)
    {
        actor = Live(actor);
        if (actor == null) return default;
        return new PersonView(actor, actor.GetPersonalIdentity(), People.Of(actor));
    }

    public static PersonView Of(PersonalClanIdentity identity)
    {
        if (identity == null) return default;
        // 族谱说在世、不是虚拟族人的，才认它记着的实体(虚拟族人的 actor_id 还是旧编号，那个实体早没了)
        Actor body = identity.is_alive && !identity.is_virtual ? Live(identity._actor) : null;
        Person record = People.OfIdentity(identity.id) ?? (body != null ? People.Of(body) : null);
        return new PersonView(body, identity, record);
    }

    public static PersonView Of(Person person)
    {
        if (person == null) return default;
        Actor body = People.Body(person);
        PersonalClanIdentity identity = person.identity > 0 ? SpecificClanManager.getPerson(person.identity) : null;
        // 刚落成、人物表还没挪到新编号的：族谱已不是虚拟族人、记着的实体活着，取那个实体(不然成了"没有实体又在世"的幽灵)
        if (body == null && identity != null && identity.is_alive && !identity.is_virtual) body = Live(identity._actor);
        return new PersonView(body, identity ?? body?.GetPersonalIdentity(), person);
    }

    // 按记下的单位编号、族谱编号找(不落成)
    public static PersonView Of(long actorId, long identityId)
    {
        PersonalClanIdentity identity = identityId > 0 ? SpecificClanManager.getPerson(identityId) : null;
        if (identity != null) return Of(identity);
        Actor body = actorId > 0 ? Live(World.world?.units?.get(actorId)) : null;
        if (body != null) return Of(body);
        Person record = PersonRef.Look(actorId, identityId);
        if (record != null) return Of(record);
        identity = actorId > 0 ? SpecificClanManager.PersonByActorId(actorId) : null;
        return identity != null ? Of(identity) : default;
    }

    public bool Exists => Body != null || Identity != null || Record != null;
    public bool OnMap => Body != null;

    // 在世：有实体的看实体；没有的看族谱，族谱也没有看人物表
    public bool Alive => Body != null || (Identity != null ? Identity.is_alive : Record?.Alive == true);

    // 虚拟族人：在世、地图上没有实体
    public bool Virtual => Body == null && Alive;

    public long Id => Body?.data?.id ?? Record?.id ?? (Identity != null && Identity.actor_id > 0 ? Identity.actor_id : -1L);

    public string Name => Body != null ? Body.getName() : !string.IsNullOrEmpty(Identity?.name) ? Identity.name : Record?.name ?? "";

    public int Age
    {
        get
        {
            if (Body != null) return Body.getAge();
            if (Identity != null) return Identity.age;
            if (Record == null || Record.birth < 0d || World.world == null) return -1;
            double end = Record.death >= 0d ? Record.death : World.world.getCurWorldTime();
            return Math.Max(0, (int)((end - Record.birth) / 60d));
        }
    }

    public bool Adult => Body != null ? Body.isAdult() : Age >= KinRoster.AdultAge;

    public ActorSex Sex => Body?.data?.sex ?? Identity?.sex ?? Record?.sex ?? ActorSex.Male;

    public bool Male => Sex == ActorSex.Male;

    // 所在城：有实体的看实体，虚拟族人看族谱记下的城，再看人物表；故人、城没了为空
    public City City
    {
        get
        {
            if (Body != null) return Body.city;
            if (!Alive) return null;
            // 族谱里的人只认族谱记的城(候选、落成都按它挑人，见 KinRoster、VirtualGenealogySystem.FindHomeCity)；
            // 人物表记的城只给没有族谱身份的人兜底
            long id = Identity != null ? Identity.virtual_city_id : Record?.city ?? -1L;
            City city = id > 0 ? World.world?.cities?.get(id) : null;
            return city?.data == null || city.isRekt() ? null : city;
        }
    }

    public Kingdom Kingdom
    {
        get
        {
            if (Body != null) return Body.kingdom;
            if (!Alive) return null;
            // 没有实体的跟着所在城现在的主人走；族谱里的人城没了就没有国(人物表记的是并回人口前的旧国)，
            // 没有族谱身份的才看人物表记的国
            Kingdom kingdom = City?.kingdom;
            if (kingdom != null || Identity != null) return kingdom;
            kingdom = Record != null && Record.kingdom > 0 ? World.world?.kingdoms?.get(Record.kingdom) : null;
            return kingdom?.data != null && !kingdom.isRekt() ? kingdom : null;
        }
    }

    // 名望：实体的名望；虚拟族人按并回人口时的名望逐年衰减；故人看人物表
    public int Renown
    {
        get
        {
            if (Body != null) return Body.renown;
            if (Identity != null && Identity.is_alive && Identity.is_virtual) return VirtualGenealogySystem.VirtualRenown(Identity);
            return Record?.renown ?? 0;
        }
    }

    // 钱：实体身上的钱；虚拟族人的钱包。读与记(AddMoney)一个口径——记进钱包的从钱包读，记进人物表的从人物表读：
    // 在世的虚拟族人认钱包(还没有钱包的照人物表)；其余的(族谱上不算虚拟却留着旧钱包的)认人物表，人物表也没有才看旧钱包
    public long Money
    {
        get
        {
            if (Body != null) return Body.money;
            if (Identity != null && Identity.is_alive && Identity.is_virtual && Identity.wallet_reserve != null)
                return Identity.wallet_reserve.cash;
            if (Record != null) return Record.money;
            return Identity?.wallet_reserve?.cash ?? 0;
        }
    }

    public bool HasTrait(string trait)
    {
        if (string.IsNullOrEmpty(trait)) return false;
        if (Body != null) return Body.hasTrait(trait);
        return Record?.traits?.Contains(trait) == true;
    }

    public IEnumerable<string> Traits()
    {
        if (Body != null)
        {
            // 核心里的替身人物可能还没建特质表
            var own = Body.getTraits();
            if (own == null) yield break;
            foreach (ActorTrait trait in own)
                if (trait?.id != null) yield return trait.id;
            yield break;
        }
        if (Record?.traits == null) yield break;
        foreach (string trait in Record.traits) yield return trait;
    }

    // 才干：stewardship / warfare / intelligence / diplomacy
    public int Stat(string key)
    {
        // 终端君主戴着的佩饰的加成(见 TerminalHost.WornStat)：只在取数时加上，摘下就没了
        int worn = EmpireCraft.Scripts.Terminal.TerminalHost.WornStat(Id, key);
        if (Body?.stats != null) return (int)Body.stats[key] + worn;
        if (Record == null) return worn;
        return worn + key switch
        {
            "stewardship" => Record.stewardship,
            "warfare" => Record.warfare,
            "intelligence" => Record.intelligence,
            "diplomacy" => Record.diplomacy,
            _ => 0
        };
    }

    // 君主：原版 king 实体，或君主改纯数据的国里国官职的任上者(多是纯数据人，见 KingdomRulers)。是哪国的用 KingdomRulers.RealmOf/RealmsOf
    public bool IsKing => KingdomRulers.IsRuler(this);
    // 城主：原版城主实体，或纯净地图下城官职的任上者(多是纯数据人，见 CityLeaders)
    public bool IsCityLeader => CityLeaders.CityOf(this) != null;

    // 在朝(在任官员、君主、城主)：有实体的看实体；虚拟族人看扩展数据记的在任(纯净地图下的数据官员)，再看族谱记下的官名
    public bool OnOffice
    {
        get
        {
            if (!Alive) return false;
            if (Body != null) return Body.IsOnOffice() || Body.isKing() || Body.isCityLeader();
            // (纯数据君主、城主落成的实体任着国官职、城官职，IsOnOffice 已是真)
            // 有扩展数据的(当过官、中过举、数据官员)只看在任：族谱记的官名卸任后不清(是生平快照)；没有扩展数据的旧档看官名
            if (InOffice) return true;
            return (Id <= 0 || PersonExtras.Get(Id) == null) && !string.IsNullOrWhiteSpace(Identity?.officeName);
        }
    }

    // 在任官员(2026-12-01 朝堂人物纯数据化第 7 期：纯净地图下官员是纯数据)：有实体的同 actor.IsOnOffice；
    // 没有实体的看按人物编号放的扩展数据(PersonExtras)——记着在任、官职还在、官职上挂的就是这个人
    public bool InOffice
    {
        get
        {
            if (!Alive) return false;
            if (Body != null) return Body.IsOnOffice();
            return CurrentOffice != null;
        }
    }

    // 没有实体的人任上的官职(不在任为空；有实体的用 actor.GetOffice)
    public EmpireCraft.Scripts.Regimes.OfficeObject CurrentOffice
    {
        get
        {
            if (Body != null || !Alive || Id <= 0) return null;
            ActorExtension.ActorExtraData data = PersonExtras.Get(Id);
            if (data == null || !data.is_on_office ||
                !EmpireCraft.Scripts.Regimes.OfficeManager.Offices.TryGetValue(data.OfficeId,
                    out EmpireCraft.Scripts.Regimes.OfficeObject office)) return null;
            return office != null && office.actor_id == Id ? office : null;
        }
    }

    #region 写

    public void AddRenown(int amount)
    {
        if (amount == 0) return;
        if (Body != null)
        {
            Body.data.renown = Math.Max(0, Body.data.renown + amount);
            return;
        }
        if (Identity != null && Identity.is_alive && Identity.is_virtual)
        {
            // 虚拟名望按并回人口以来的年数衰减着算(VirtualRenown)：把底数折回去，衰减后正好是加过的数；
            // 不动 virtual_since(它也管着虚拟族人的岁数)
            int now = Math.Max(0, VirtualGenealogySystem.VirtualRenown(Identity) + amount);
            double years = Identity.virtual_since >= 0d && World.world != null ? Math.Max(0d, Date.getYearsSince(Identity.virtual_since)) : 0d;
            double factor = Math.Pow(1d - RenownSystem.Decay, Math.Min(years, 200d));
            double basis = factor > 0d ? Math.Round(now / factor) : now;
            // 虚拟年头太长时底数会超出 int：封顶(衰减后略低于加过的数，不会变负清零)
            Identity.virtual_renown = basis >= int.MaxValue ? int.MaxValue : (int)basis;
            if (Record != null) Record.renown = now;
            return;
        }
        if (Record != null) Record.renown = Math.Max(0, Record.renown + amount);
    }

    public void AddMoney(int amount)
    {
        if (amount == 0) return;
        if (Body != null)
        {
            // 走原版的进出账(模组在 addMoney 上记收入)
            if (amount > 0) Body.addMoney(amount);
            else Body.spendMoney(Math.Min(-amount, Body.money));
            return;
        }
        if (Identity != null && Identity.is_alive && Identity.is_virtual)
        {
            // 头一回建钱包：以人物表记的钱为底(Money 这时读的就是它)，不从零起
            WalletReserve wallet = Identity.wallet_reserve ??= new WalletReserve { cash = Math.Max(0, Record?.money ?? 0) };
            wallet.cash = Math.Max(0L, wallet.cash + amount);
            if (Record != null) Record.money = (int)Math.Min(int.MaxValue, wallet.cash);
            return;
        }
        if (Record != null) Record.money = Math.Max(0, Record.money + amount);
    }

    public void AddTrait(string trait)
    {
        if (string.IsNullOrEmpty(trait)) return;
        if (Body != null)
        {
            if (!Body.hasTrait(trait)) Body.addTrait(trait);
            return;
        }
        if (Record == null) return;
        Record.traits ??= new List<string>();
        if (Record.traits.Contains(trait)) return;
        Record.traits.Add(trait);
        // 中了科名：候补官员名册里挪到新的位置(见 OfficeCandidateRoster)
        if (trait is "juren" or "gongshi" or "jingshi") EmpireCraft.Scripts.HelperFunc.OfficeCandidateRoster.Remember(this);
    }

    public void RemoveTrait(string trait)
    {
        if (string.IsNullOrEmpty(trait)) return;
        if (Body != null)
        {
            if (Body.hasTrait(trait)) Body.removeTrait(trait);
            return;
        }
        Record?.traits?.Remove(trait);
    }

    // 改姓(宗族改名)：有实体的照原版改名字；虚拟族人、故人改族谱与人物表里记的名字
    public void SetSurname(string surname)
    {
        if (string.IsNullOrWhiteSpace(surname)) return;
        if (Body != null)
        {
            Body.GetModName().familyName = surname;
            Body.GetModName().SetName(Body);
            if (Identity != null) Identity.name = Body.getName();
            return;
        }
        if (Identity == null) return;
        OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(Identity.culture ?? "", out var rule);
        bool invert = rule?.Unit?.is_invert == true;
        string given = Identity.given_name;
        if (string.IsNullOrWhiteSpace(given))
        {
            // 旧档没记名：从全名里拆(姓在前取末段，姓在后取首段)
            string[] parts = (Identity.name ?? "").SplitNameParts();
            given = parts.Length > 1 ? invert ? parts[0] : parts[parts.Length - 1] : Identity.name ?? "";
            Identity.given_name = given;
        }
        Identity.surname = surname;
        Identity.name = ComposeName(rule, Sex, surname, given);
        if (Record != null)
        {
            Record.name = Identity.name;
            Record.given = given;
        }
    }

    // 没有实在其人的角色(教首、辩经的人…)按文化起一个全名：名照字表，姓照本文化的氏族名。同一个 seed 总是同一个名字
    internal static string InventName(string culture, long seed, bool surnamed = true)
    {
        string given = CultureService.GenerateCulturalName(MetaType.Unit, seed, culture, ActorSex.Male) ?? "";
        if (!surnamed || !OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture ?? "", out Setting rule)) return given;
        string[] parts = given.SplitNameParts();
        if (parts.Length > 1) return given;
        string surname = TemplateNameRepair.SurnameOf(CultureService.GenerateCulturalName(MetaType.Clan, seed * 7 + 3, culture), culture);
        return ComposeName(rule, ActorSex.Male, surname, given);
    }

    // 按文化的起名规矩拼全名：姓名先后(is_invert)、姓带性别后缀(has_sex_post，按界面语言取，同 ModName.Initialize)
    private static string ComposeName(Setting rule, ActorSex sex, string surname, string given)
    {
        string family = surname ?? "";
        if (rule?.Clan?.has_sex_post == true)
        {
            string language = OverallHelperFunc.ContentLanguage(PlayerConfig.dict.TryGetValue("language", out PlayerOptionData option) ? option.stringVal : "");
            int index = language == "ch" ? 0 : language == "cz" ? 2 : 1;
            string[] suffixes = sex == ActorSex.Female ? rule.Clan.sex_post_Female : rule.Clan.sex_post_Male;
            string post = suffixes == null || suffixes.Length == 0 ? "" : suffixes[index < suffixes.Length ? index : 0] ?? "";
            if (!string.IsNullOrEmpty(post) && !family.Contains(post)) family += post;
        }
        if (string.IsNullOrWhiteSpace(family)) return given ?? "";
        return rule?.Unit?.is_invert == true
            ? OverallHelperFunc.JoinNameParts(given, family)
            : OverallHelperFunc.JoinNameParts(family, given);
    }

    // 迁到某城：有实体的入城；虚拟族人改族谱记下的城
    public void MoveTo(City city)
    {
        if (city?.data == null || city.isRekt()) return;
        if (Body != null)
        {
            if (Body.city != city) Body.joinCity(city);
            return;
        }
        if (Identity != null && Identity.is_alive && Identity.is_virtual) Identity.virtual_city_id = city.id;
        if (Record != null) Record.city = city.id;
    }

    // 记一笔生平：有实体的照实体的国号年号记；没有的记进族谱
    public void Note(string content, string eventKey = "", long relatedActorId = -1L, long relatedIdentityId = -1L,
        bool major = false)
    {
        if (Body != null)
        {
            Body.RecordPersonalHistory(content, eventKey, relatedActorId, relatedIdentityId, major);
            return;
        }
        Kingdom kingdom = Kingdom;
        Empire empire = kingdom?.GetEmpire();
        Identity?.RecordPersonalHistory(content, empire?.GetYearNameWithTime(), kingdom?.GetKingdomName(), empire?.id ?? -1L,
            eventKey, relatedActorId, relatedIdentityId, major);
    }

    #endregion
}
