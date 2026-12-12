using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 头衔按人认(2026-12-02 朝堂人物纯数据化第 7 期第 5 步第三段，见 Docs/virtual-people-phase7-2026-12-01.md「7.5 君主改纯数据」)。
// 以前头衔挂在实体上：KingdomTitle.owner 是实体，名下的头衔记在实体的扩展数据(owned_title)里；君主改纯数据以后君主多半没有实体。
// 现在一块头衔的主人这样认(Owner)：
//   1. 记着的实体还在 → 就是他；
//   2. 没有实体、头衔上按族谱身份记着的人还在世(data.owner_identity) → 是他(并回人口不是失主)；
//   3. 都没有：头衔记在哪个君主纯数据的国名下(RealmTitles)，就算那国国君的——本国头衔跟君位走，
//      换君、空位后新君即位都不用逐块交接(同以前"头衔记回国里、新君即位再接")。
//   记着的人在世但已不是任何一国之君、头衔又记在某国名下的，按 3 算(被废的旧君不压着本国头衔)。
// 没启用纯数据君主的世界(KingdomRulers.Active 为假)只走第 1 条，同以前。
// 落成：纯数据君主为办事落成实体时，名下的头衔当场接到实体上(SyncBody：扩展数据的 owned_title、头衔的 owner 都补齐)，
//       所以各处收实体的头衔函数拿到落成的君主照旧能用；并回时只放开实体(Detach / KingdomTitle.SetOwner 的并回口)。
// 各处要问"是谁的"用 Owner/Owns，要名下头衔用 Titles，要交接用 Grant/Drop/Enthrone/Bequeath；
// 头衔相关的判断(能不能取、能不能毁、能不能求)有人物版，没有实体的君主也判得了
public static class TitleHolders
{
    #region 版本(名下头衔有变动：落成实体的头衔名单下回重对)

    private static int _version = 1;

    public static void Touch()
    {
        _version++;
        _realmMapAt = int.MinValue;
    }

    #endregion

    #region 主人

    // 这块头衔的主人(有没有实体都认)。没有为 default
    public static PersonView Owner(KingdomTitle title)
    {
        if (title?.data == null || title.isRekt()) return default;
        Actor body = title.OwnerBodyRaw;
        if (body?.data != null && !body.isRekt() && body.isAlive()) return PersonView.Of(body);
        if (!KingdomRulers.Active) return default;
        PersonView named = Named(title);
        if (named.Exists && KingdomRulers.IsRuler(named)) return named;
        Kingdom realm = RealmHolding(title);
        if (realm != null)
        {
            PersonView ruler = realm.RulerPerson();
            // 空位：记着的人还在世就还是他的，否则暂时无主(新君即位自然接上)
            return ruler.Exists ? ruler : named;
        }
        return named;
    }

    // 头衔上按族谱身份记着的人(在世才算)
    private static PersonView Named(KingdomTitle title)
    {
        long id = title.data.owner_identity;
        if (id <= 0) return default;
        PersonalClanIdentity identity = SpecificClanManager.getPerson(id);
        return identity != null && identity.is_alive ? PersonView.Of(identity) : default;
    }

    internal static bool ExplicitOwnerAlive(KingdomTitle title) => title?.data != null && Named(title).Exists;

    // 两个视图是不是同一个人(族谱身份优先；没有族谱身份的比编号)
    public static bool Same(PersonView a, PersonView b)
    {
        if (!a.Exists || !b.Exists) return false;
        if (a.Body != null && b.Body != null) return a.Body == b.Body;
        if (a.Identity != null && b.Identity != null) return a.Identity.id == b.Identity.id;
        long id = a.Id;
        return id > 0 && id == b.Id;
    }

    public static bool Owns(PersonView person, KingdomTitle title) => person.Exists && Same(Owner(title), person);

    public static bool Owns(Actor actor, KingdomTitle title)
    {
        if (actor == null || title == null) return false;
        if (title.OwnerBodyRaw == actor) return true;
        return KingdomRulers.Active && Owns(PersonView.Of(actor), title);
    }

    // 这国国君名下有没有这块头衔(代替 title.owner == kingdom.king)
    public static bool HeldByRuler(Kingdom kingdom, KingdomTitle title)
    {
        if (kingdom == null || title == null) return false;
        if (!KingdomRulers.Active) return kingdom.king != null && title.OwnerBodyRaw == kingdom.king;
        PersonView ruler = kingdom.RulerPerson();
        return ruler.Exists && Owns(ruler, title);
    }

    // "头衔的主人是这国国君，或头衔眼下无主而国君名单上有它"(各处挑主头衔的老口径：title.owner == king || title.owner == null && 名单里有)。
    // owned 传国君名下的头衔，不传当场取
    public static bool RulerHoldsOrListed(Kingdom kingdom, KingdomTitle title, List<long> owned)
    {
        if (kingdom == null || title?.data == null) return false;
        PersonView ruler = kingdom.RulerPerson();
        if (!ruler.Exists) return false;
        if (!KingdomRulers.Active)
        {
            Actor body = title.OwnerBodyRaw;
            if (body == ruler.Body) return true;
            return body == null && (owned ?? Titles(ruler)).Contains(title.id);
        }
        PersonView owner = Owner(title);
        if (owner.Exists) return Same(owner, ruler);
        return (owned ?? Titles(ruler)).Contains(title.id);
    }

    // 跋扈值(按人：没有实体的读扩展数据里的官身)
    public static int Defiance(PersonView person)
    {
        if (!person.Exists) return 0;
        if (person.Body != null) return person.Body.GetViolateValue();
        return PersonExtras.Get(person.Id)?.officeIdentity?.ViolateLevel ?? 0;
    }

    // 主人所在的国(君主看他君临的国，别的人看所在的国)。代替 title.owner?.kingdom
    public static Kingdom OwnerRealm(KingdomTitle title)
    {
        PersonView owner = Owner(title);
        if (!owner.Exists) return null;
        return KingdomRulers.RealmOf(owner) ?? owner.Kingdom;
    }

    // 主人是不是皇帝(帝国核心之主)
    public static bool OwnerIsEmperor(KingdomTitle title) => IsEmperor(Owner(title));

    public static bool IsEmperor(PersonView person)
    {
        if (!person.Exists) return false;
        if (person.Body != null && person.Body.IsEmperor()) return true;
        Kingdom realm = KingdomRulers.RealmOf(person);
        return realm != null && realm.IsEmpire() && realm.GetEmpire()?.CoreKingdom == realm;
    }

    #endregion

    #region 头衔记在哪国名下(君主纯数据的国)

    private static readonly Dictionary<long, Kingdom> RealmMap = new();
    private static int _realmMapAt = int.MinValue;

    private static bool Lists(Kingdom kingdom, KingdomTitle title)
    {
        if (kingdom?.data == null || kingdom.isRekt() || !KingdomRulers.DataMode(kingdom)) return false;
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        return data != null && (data.MainTitle == title.id || data.RealmTitles?.Contains(title.id) == true);
    }

    // 各国名下的头衔表是各处直接改的：反查表半秒重建一回，命中时再核对一遍
    private static Kingdom RealmHolding(KingdomTitle title)
    {
        Kingdom main = title.main_kingdom;
        if (main != null && Lists(main, title)) return main;
        int now = Environment.TickCount;
        if (_realmMapAt == int.MinValue || unchecked(now - _realmMapAt) > 500 || unchecked(now - _realmMapAt) < 0)
        {
            RealmMap.Clear();
            _realmMapAt = now;
            if (World.world?.kingdoms != null)
                foreach (Kingdom kingdom in World.world.kingdoms)
                {
                    if (kingdom?.data == null || kingdom.isRekt() || !KingdomRulers.DataMode(kingdom)) continue;
                    List<long> ids = kingdom.GetOrCreate()?.RealmTitles;
                    if (ids == null) continue;
                    foreach (long id in ids)
                        if (!RealmMap.ContainsKey(id)) RealmMap[id] = kingdom;
                }
        }
        return RealmMap.TryGetValue(title.id, out Kingdom found) && Lists(found, title) ? found : null;
    }

    #endregion

    #region 名下的头衔

    // 这个人名下的头衔(主头衔在前)。有实体的是他扩展数据里那张名单本身(纯数据君主落成的先对齐)；没有实体的是当场算出的一份
    public static List<long> Titles(PersonView person)
    {
        if (!person.Exists || !person.Alive) return new List<long>();
        if (person.Body != null) return person.Body.GetOwnedTitle() ?? new List<long>();
        if (!KingdomRulers.Active || ModClass.KINGDOM_TITLE_MANAGER == null) return new List<long>();
        return Compute(person);
    }

    public static bool HasAny(PersonView person)
    {
        if (!person.Exists || !person.Alive) return false;
        if (person.Body != null) return person.Body.HasTitle();
        return Titles(person).Count > 0;
    }

    public static KingdomTitle MainTitle(PersonView person)
    {
        List<long> titles = Titles(person);
        return titles.Count == 0 ? null : ModClass.KINGDOM_TITLE_MANAGER.get(titles[0]);
    }

    private static List<long> Compute(PersonView person)
    {
        var result = new List<long>();
        Kingdom home = KingdomRulers.RealmOf(person);
        long main = home?.GetOrCreate()?.MainTitle ?? -1L;
        // 不是君主的人(官员、宗室、世家子弟，问的绝大多数)名下只可能有两种头衔：头衔上按族谱身份记着他的；主人实体还在的(少见，照旧细认)。
        // 记在某国名下、跟君位走的头衔轮不到他，不必逐块认主人——认一块要翻族谱、官职表、各国名下的头衔表，
        // 一两百块头衔逐块认，问一个人一回就上百微秒，而入派、封爵、朋党立场是逐人问的(2026-12-07 核心计时：帝国检查、定类别、天命检查因此各贵一倍)
        long plain = home == null ? person.Identity?.id ?? -1L : -1L;
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
        {
            if (title?.data == null || title.isRekt()) continue;
            if (plain > 0L && title.data.owner_identity != plain && !HasLiveBody(title)) continue;
            if (!Owns(person, title)) continue;
            if (title.id == main) result.Insert(0, title.id);
            else result.Add(title.id);
        }
        return result;
    }

    // 头衔上记着的主人实体还在(Owner 的第 1 条)
    private static bool HasLiveBody(KingdomTitle title)
    {
        Actor body = title.OwnerBodyRaw;
        return body?.data != null && !body.isRekt() && body.isAlive();
    }

    // 想要的法理(求而未得，见 AddAcquireTitle)：按人物编号记在扩展数据里
    public static List<long> Wanted(PersonView person, bool create = false)
    {
        if (person.Body != null) return person.Body.GetAcquireTitle();
        long id = person.Id;
        if (id <= 0) return create ? new List<long>() : null;
        ActorExtension.ActorExtraData data = create ? PersonExtras.GetOrCreate(id) : PersonExtras.Get(id);
        if (data == null) return null;
        if (create) data.want_acuired_title ??= new List<long>();
        return data.want_acuired_title;
    }

    #endregion

    #region 交接

    // 归他(原主人放手，不触发原主人那边失去主头衔的后续——同各处原来的"从旧主名单上删掉、挂到新主名下")
    public static void Grant(PersonView person, KingdomTitle title)
    {
        if (title?.data == null || title.isRekt() || !person.Exists || !person.Alive) return;
        Actor body = person.Body;
        Actor previous = title.OwnerBodyRaw;
        if (previous != null && previous != body) previous.GetOwnedTitle()?.Remove(title.id);
        if (body != null)
        {
            body.AddOwnedTitle(title);
            if (title.OwnerBodyRaw != body) title.owner = body;
            return;
        }
        if (person.Identity == null) return;
        title.SetOwnerIdentity(person.Identity);
        Kingdom realm = KingdomRulers.RealmOf(person);
        if (realm != null && realm.IsTitleWithinRealm(title)) realm.RegisterRealmTitle(title);
    }

    // 他交出这块头衔(同 actor.removeTitle：是本国主头衔的一并摘掉、从本国名下除名)
    public static void Drop(PersonView person, KingdomTitle title)
    {
        if (title?.data == null || !person.Exists) return;
        if (person.Body != null)
        {
            person.Body.removeTitle(title);
            return;
        }
        if (!Owns(person, title)) return;
        Kingdom realm = KingdomRulers.RealmOf(person);
        if (realm != null && !realm.isRekt())
        {
            if (!IsEmperor(person))
            {
                if (realm.GetKingdomName() == title.data.name) realm.EmpireLeave();
                if (realm.GetMainTitle() == title)
                {
                    realm.RemoveMainTitle();
                    EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(realm);
                }
            }
            realm.UnregisterRealmTitle(title);
        }
        title.owner = null;
    }

    // 这块头衔没有主人了(主人那边照 Drop 办)
    public static void Release(KingdomTitle title)
    {
        if (title?.data == null) return;
        PersonView owner = Owner(title);
        if (owner.Exists) Drop(owner, title);
        if (title.OwnerBodyRaw != null || title.data.owner_identity > 0) title.owner = null;
    }

    // 新君接本国名下的头衔(即位入口用；有实体同 kingdom.TransferRealmTitlesToRuler，没有实体的按人记)。
    // 不调也成立(本国名下的头衔本来就算国君的，见 Owner 第 3 条)，调了是把旧君记着的名字换掉、主头衔排到最前
    public static void Enthrone(Kingdom kingdom, PersonView ruler)
    {
        if (kingdom?.data == null || kingdom.isRekt() || !ruler.Exists || !ruler.Alive) return;
        if (ruler.Body != null && ruler.Body.kingdom == kingdom)
        {
            kingdom.TransferRealmTitlesToRuler(ruler.Body);
            return;
        }
        if (!KingdomRulers.DataMode(kingdom)) return;
        foreach (long titleId in kingdom.GetRealmTitleIds().ToList())
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(titleId);
            if (title == null || title.isRekt() || Owns(ruler, title) && title.data.owner_identity == (ruler.Identity?.id ?? -2L)) continue;
            Grant(ruler, title);
        }
    }

    // 身后事(没有实体的死者也走)：本国名下的留在国里(新君即位自然接上)，其余的交储君，没有储君的放掉。
    // realmTitleIds 传身故前记下的本国头衔(KingdomRulers.Demise.RealmTitleIds)，没有传空
    public static void Bequeath(PersonView dead, PersonView heir, ICollection<long> realmTitleIds)
    {
        if (!dead.Exists || ModClass.KINGDOM_TITLE_MANAGER == null) return;
        long identity = dead.Identity?.id ?? -1L;
        Actor body = dead.Body;
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER.ToList())
        {
            if (title?.data == null || title.isRekt()) continue;
            bool his = body != null && title.OwnerBodyRaw == body || identity > 0 && title.data.owner_identity == identity;
            if (!his) continue;
            if (realmTitleIds != null && realmTitleIds.Contains(title.id))
            {
                body?.GetOwnedTitle()?.Remove(title.id);
                title.owner = null;
            }
            else if (heir.Exists && heir.Alive && !Same(heir, dead)) Grant(heir, title);
            else
            {
                body?.GetOwnedTitle()?.Remove(title.id);
                title.owner = null;
            }
        }
    }

    #endregion

    #region 落成 / 并回

    // 头衔的主人眼下没有实体：他又落成了(族谱身份记着的实体活着)就接回来，返回那个实体；没有返回空。KingdomTitle.owner 的取值口
    internal static Actor Reattach(KingdomTitle title)
    {
        if (title?.data == null) return null;
        PersonView owner = Owner(title);
        Actor body = owner.Body;
        if (body == null) return null;
        Adopt(title, body);
        return body;
    }

    private static void Adopt(KingdomTitle title, Actor body)
    {
        if (title.OwnerBodyRaw == body) return;
        title.AttachBody(body);
        PersonalClanIdentity identity = body.GetPersonalIdentity();
        if (identity != null) title.data.owner_identity = identity.id;
        List<long> owned = body.GetOrCreate()?.owned_title;
        if (owned != null && !owned.Contains(title.id)) owned.Add(title.id);
    }

    private static readonly Dictionary<long, int> Synced = new();

    // 纯数据君主落成的实体：名下的头衔(按人记的、本国名下的)补到实体的名单与头衔的 owner 上。actor.GetOwnedTitle 每次取名单前调，
    // 名下头衔没变动(版本没变)时只是一次字典查找
    internal static void SyncBody(Actor actor)
    {
        if (!KingdomRulers.Active || actor?.data == null || ModClass.KINGDOM_TITLE_MANAGER == null) return;
        // 不是君主的(绝大多数实体)查一次扩展数据就返回
        if (actor.isKing() || !actor.IsRulerPerson()) return;
        long id = actor.data.id;
        if (Synced.TryGetValue(id, out int seen) && seen == _version) return;
        if (Synced.Count > 4096) Synced.Clear();
        Synced[id] = _version;
        PersonView person = PersonView.Of(actor);
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
        {
            if (title?.data == null || title.isRekt() || title.OwnerBodyRaw == actor) continue;
            if (Owns(person, title)) Adopt(title, actor);
        }
        Kingdom home = KingdomRulers.RealmOf(person);
        long main = home?.GetOrCreate()?.MainTitle ?? -1L;
        List<long> owned = actor.GetOrCreate()?.owned_title;
        if (owned != null && main > 0)
        {
            int index = owned.IndexOf(main);
            if (index > 0)
            {
                owned.RemoveAt(index);
                owned.Insert(0, main);
            }
        }
    }

    // 实体要并回之前：他名下(头衔的 owner 是这个实体)的头衔补记族谱身份。并回的次序是先摘族谱身份(TryVirtualize)、再放头衔
    // (PersonDeath.OnFolded → Detach → DropBody)，到放头衔时实体身上已取不到身份；旧档的头衔只按实体记(owner_identity 是新字段)、
    // 族谱身份是并回前才补的，都靠这里先记上——不然本国名单以外的头衔并回后成了无主
    internal static void NoteOwner(Actor body)
    {
        if (body?.data == null || ModClass.KINGDOM_TITLE_MANAGER == null) return;
        PersonalClanIdentity identity = body.GetPersonalIdentity();
        if (identity == null) return;
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
            if (title?.data != null && title.OwnerBodyRaw == body && title.data.owner_identity != identity.id)
                title.data.owner_identity = identity.id;
    }

    // 实体并回人口(不是身故)：纯数据君主的头衔还是他的，只放开实体，返回真；别的人返回假(照旧放掉头衔)。
    // PersonDeath.OnFolded 里代替 KingdomRulers.ParkTitles 用
    public static bool Detach(Actor actor)
    {
        if (!KingdomRulers.Active || actor?.data == null || !actor.IsRulerPerson() || actor.isKing()) return false;
        if (ModClass.KINGDOM_TITLE_MANAGER == null) return true;
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
            if (title?.data != null && title.OwnerBodyRaw == actor) title.DropBody();
        actor.GetOrCreate()?.owned_title?.Clear();
        return true;
    }

    // KingdomTitle.SetOwner(null) 的并回口：主人是纯数据君主的在世实体时，"放掉"只放开实体
    internal static bool KeepsOnFold(KingdomTitle title)
    {
        if (!KingdomRulers.Active) return false;
        Actor body = title?.OwnerBodyRaw;
        return body?.data != null && !body.isRekt() && body.isAlive() && !body.isKing() && body.IsRulerPerson() &&
               body.GetPersonalIdentity() != null;
    }

    #endregion

    #region 判断与办事的人物版(君主没有实体也判得了；actor 版都转到这里)

    // 能不能求法理(索取法理之战)
    public static bool CanAcquire(PersonView person)
    {
        Kingdom kingdom = KingdomRulers.RealmOf(person);
        return kingdom != null && kingdom.CanPursueDeJureTitle() && Acquirable(person).Count > 0;
    }

    // 可以开战索取的法理：本国城市所属、不在自己名下、够条件宣战的
    public static List<KingdomTitle> Acquirable(PersonView person)
    {
        List<KingdomTitle> titles = new();
        Kingdom kingdom = KingdomRulers.RealmOf(person);
        if (kingdom?.cities == null) return titles;
        foreach (City city in kingdom.cities)
        {
            if (city == null || !city.hasTitle()) continue;
            KingdomTitle title = city.GetTitle();
            if (title?.data == null || titles.Contains(title) || Owns(person, title)) continue;
            Kingdom holder = title.FindRealmTitleHolder();
            if (kingdom.CanDeclareDeJureTitleWar(holder, title)) titles.Add(title);
        }
        return titles;
    }

    public static bool CanTake(PersonView person) => Takeable(person).Any();

    // 可取的法理：本国控制的在前，其余不经战争就能取的在后(各算一次)，再按归属筛
    public static IEnumerable<KingdomTitle> Takeable(PersonView person)
    {
        Kingdom kingdom = KingdomRulers.RealmOf(person);
        if (kingdom == null || kingdom.isRekt()) yield break;

        var seen = new HashSet<KingdomTitle>();
        List<long> acquiredTitles = null;
        foreach (KingdomTitle title in kingdom.GetControlledTitle())
        {
            if (title == null || title.isRekt() || title.data == null || !seen.Add(title)) continue;
            if (Fits(title, kingdom.CanAcquireDeJureTitleWithoutWar(title))) yield return title;
        }
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
        {
            if (title == null || seen.Contains(title) || !kingdom.CanAcquireDeJureTitleWithoutWar(title)) continue;
            seen.Add(title);
            if (Fits(title, true)) yield return title;
        }

        bool Fits(KingdomTitle title, bool withoutWar)
        {
            if (Owns(person, title)) return false;
            if (kingdom.IsDeJureTitleHeldBySovereign(title)) return false;
            if (LvLingProtected(title, kingdom)) return false;
            if (withoutWar) return true;
            Kingdom realmHolder = title.FindRealmTitleHolder();
            if (realmHolder != null && realmHolder != kingdom) return false;
            PersonView owner = Owner(title);
            if (!owner.Exists || !IsEmperor(owner)) return true;
            acquiredTitles ??= Wanted(person) ?? new List<long>();
            return !Same(owner, person) && !acquiredTitles.Contains(title.id);
        }
    }

    private static bool LvLingProtected(KingdomTitle title, Kingdom claimant)
    {
        EmpireCore core = title?.title_capital?.GetEmpireCore();
        if (core == null || claimant == null) return false;
        Empire empire = EmpireCoreManager.GetEmpires(core).FirstOrDefault(e => e != null && !e.IsArchived());
        return empire != null && claimant.IsDeJureTitleAcquisitionBlocked(empire);
    }

    // 取头衔(kingdom_get_title 的结果)。返回取到的(含只记了"想要"的皇帝名下头衔，同以前)
    public static List<KingdomTitle> Take(PersonView person)
    {
        List<KingdomTitle> taken = new List<KingdomTitle>();
        Kingdom kingdom = KingdomRulers.RealmOf(person);
        if (kingdom == null || kingdom.HasTakenAlliance()) return taken;
        foreach (KingdomTitle t in Takeable(person).ToList())
        {
            if (kingdom.CanAcquireDeJureTitleWithoutWar(t))
            {
                Kingdom previousRealm = t.FindRealmTitleHolder();
                if (kingdom.InheritRealmTitles(previousRealm, new[] { t.id }).Contains(t))
                {
                    taken.Add(t);
                    if (kingdom.GetMainTitle() == null) kingdom.SetMainTitle(t);
                }
                continue;
            }
            PersonView owner = Owner(t);
            if (owner.Exists && IsEmperor(owner))
            {
                List<long> wanted = Wanted(person, create: true);
                if (wanted != null && !wanted.Contains(t.id)) wanted.Add(t.id);
                taken.Add(t);
                continue;
            }
            if (t.main_kingdom != null)
            {
                t.main_kingdom.RemoveMainTitle();
                t.main_kingdom = null;
            }
            if (Owns(person, t)) continue;
            taken.Add(t);
            if (owner.Exists) Drop(owner, t);
            Grant(person, t);
        }
        return taken;
    }

    // 可以销毁的法理(并进主法理)
    public static List<KingdomTitle> Destroyable(PersonView person)
    {
        List<KingdomTitle> titles = new List<KingdomTitle>();
        Kingdom kingdom = KingdomRulers.RealmOf(person) ?? person.Kingdom;
        if (kingdom == null) return titles;
        KingdomTitle mainTitle = kingdom.GetMainTitle();
        foreach (long id in Titles(person).ToList())
        {
            if (!ModClass.KINGDOM_TITLE_MANAGER.checkTitleExist(id)) continue;
            KingdomTitle kt = ModClass.KINGDOM_TITLE_MANAGER.get(id);
            if (kt == null) continue;
            // 只销毁被本国完整控制满年限的法理(它的城市会全部并入主法理)。
            // 城市分属多国(时间戳为 -1)或由别国控制(如现代国家收归中央、由省州受托管理的法理)的不能销毁，
            // 否则别国手里的城市会被整片移出法理
            if (kt.control_kingdom == kingdom && kt.data.timestamp_been_controlled > 0 &&
                kt.GetTitleBeenControlledYear() >= ModClass.TITLE_BEEN_DESTROY_TIME && kt != mainTitle)
            {
                titles.Add(kt);
            }
        }
        // 法理扩张有城市上限：销毁一个法理意味着它在本国的城市要并进主法理，并不进去的法理就不销毁
        int max = KingdomTitleManager.MaxCitiesPerTitle;
        if (max <= 0) return titles;
        int room = max - (mainTitle != null ? KingdomTitleManager.CountTitleCities(mainTitle) : 1);
        var destroyable = new List<KingdomTitle>();
        foreach (KingdomTitle kt in titles)
        {
            int absorbed = kt.getCities().Count(city => city != null && !city.isRekt() && city.kingdom == kingdom);
            if (absorbed > room) continue;
            room -= absorbed;
            destroyable.Add(kt);
        }
        return destroyable;
    }

    #endregion
}
