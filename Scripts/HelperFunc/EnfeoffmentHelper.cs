using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.HelperFunc;

// 把兄弟分封为附庸国的原语,原本只写在 TempFac_分封(周期性诉求,一次只分封一人)里；
// 提炼出来供分割继承法(一次继承事件里批量分封新君的所有合法兄弟)复用，行为完全不变。
public static class EnfeoffmentHelper
{
    // 首都身份以国家当前指针为准，不能只依赖可能尚未同步的法理编号。
    internal static bool IsRealmCapital(City city) => city != null &&
        (city.kingdom?.capital == city || city.isCapitalCity());

    // 按法理分封：可分的是核心王国手里的法理头衔(整块封出去)，但王畿不分——都城所在的头衔、
    // 以及跟帝国同名的头衔留给天子。之前是挑一座城，并且跳过帝国核心法理内的所有城市；而帝国
    // 建立时会把当时控制的全部法理都登记为核心，结果一般帝国一座可封的城都找不到，分封从不发生。
    // 城多的头衔排在前面，年长的兄弟先挑。
    // 原始政体没有封爵分土的制度，一律不分封(玩家反馈：原始体制能分封)
    public static bool RegimeForbids(Empire empire) => RegimeManager.IsPrimitive(empire?.CoreKingdom?.GetRegime()?.type);

    // 游牧几乎年年在打仗，等停战再分就永远分不了：游牧打仗时也分，只是前线的地不分(见 AtFront)
    public static bool Nomadic(Empire empire) => empire?.CoreKingdom?.GetRegime()?.type == RegimeType.YouMu;

    // 兄弟分封(新君即位分封、分封诉求)仍只有游牧战时照分，别的政体等停战：打仗时找不到不在前线的法理，
    // 即位分封会改发正统补偿、不再挂起，别的政体也放开就成了战时兄弟分不到地，所以不跟领土划分(见 DeferCity)一起改
    public static bool WarBlocks(Empire empire) => empire != null && empire.HasTerritorialWar() && !Nomadic(empire);

    // 前线：城里有敌军占着的地块，或挨着与帝国核心(或本城所属成员国)交战之国的城
    public static bool IsFrontCity(City city, Kingdom core)
    {
        if (city?.data == null || city.isRekt() || city.neighbours_cities == null) return false;
        if (city.HasOccupiedZones()) return true;
        Kingdom owner = city.kingdom;
        foreach (City other in city.neighbours_cities)
        {
            Kingdom enemy = other?.kingdom;
            if (enemy == null || other.isRekt() || enemy == core || enemy == owner) continue;
            if (FrontSystem.Hostile(core, enemy) || owner != null && owner != core && FrontSystem.Hostile(owner, enemy))
                return true;
        }
        return false;
    }

    // 划行政区、设行省、分封打下的地时先不动的城(用户 2026-10-19 选"所有政体都改")：
    // 以前帝国里任何一国有敌人，这些就整个挂起等停战；阿拉伯、封建、周制、幕府年年在打，打下的地从来设不成行省、封不出去。
    // 现在战时照样划分，只跳过前线的城、战时代管等战后分配的城(见 WartimeCustodySystem)、正与中央交战的成员的城；停战后照旧
    public static bool DeferCity(City city, Kingdom core, bool atWar) =>
        atWar && (WartimeCustodySystem.InCustody(city) || Contested(city?.kingdom, core) || IsFrontCity(city, core));

    // 正在叛乱、或与中央交战的成员：战时不从它那里划城，也不往它那里划
    public static bool Contested(Kingdom kingdom, Kingdom core) =>
        kingdom?.data != null && core != null && kingdom != core &&
        (kingdom.IsFactionRebelling() || kingdom.IsLocalRebelling() || kingdom.isInWarWith(core));

    // 法理里归本帝国的城有一座在前线就算前线(别国手里的城不算)
    public static bool AtFront(KingdomTitle title, Kingdom core)
    {
        foreach (City city in title?.getCities() ?? Enumerable.Empty<City>())
            if (InRealm(city, core) && IsFrontCity(city, core)) return true;
        return false;
    }

    public static bool TitleDeferred(KingdomTitle title, Kingdom core, bool atWar)
    {
        foreach (City city in title?.getCities() ?? Enumerable.Empty<City>())
            if (InRealm(city, core) && DeferCity(city, core, atWar)) return true;
        return false;
    }

    // 成员国有一座城在前线就算前线(周制战时改封皇子用，见 FeudalConquestService)
    public static bool KingdomAtFront(Kingdom kingdom, Kingdom core)
    {
        if (kingdom?.cities == null || kingdom.isRekt()) return false;
        foreach (City city in kingdom.cities)
            if (IsFrontCity(city, core)) return true;
        return false;
    }

    private static bool InRealm(City city, Kingdom core)
    {
        Kingdom owner = city?.kingdom;
        return owner != null && !city.isRekt() && (owner == core || owner.GetEmpire()?.CoreKingdom == core);
    }

    public static List<KingdomTitle> FindEnfeoffableTitles(Empire empire)
    {
        Kingdom coreKingdom = empire?.CoreKingdom;
        if (coreKingdom?.capital == null || ModClass.KINGDOM_TITLE_MANAGER == null || RegimeForbids(empire))
            return new List<KingdomTitle>();
        KingdomTitle capitalTitle = coreKingdom.capital.GetTitle();
        string empireName = empire.GetEmpireName();
        bool atWar = empire.HasTerritorialWar();
        return ModClass.KINGDOM_TITLE_MANAGER
            .Where(title => title != null && !title.isRekt() && title != capitalTitle &&
                            !string.Equals(title.data?.name, empireName, StringComparison.Ordinal))
            .Where(title => title.title_capital != null && !title.title_capital.isRekt() &&
                            title.title_capital.kingdom == coreKingdom && title.title_capital != coreKingdom.capital &&
                            !IsRealmCapital(title.title_capital) &&
                            // 战时代管的城等战后分配完再说
                            !EmpireCraft.Scripts.GeneralSystems.WartimeCustodySystem.InCustody(title.title_capital))
            .Where(title => !title.getCities().Any(city => city == coreKingdom.capital ||
                city?.id == coreKingdom.capital.id))
            .Where(title => !atWar || !AtFront(title, coreKingdom))
            .OrderByDescending(title => title.getCities().Count(city => city != null && !city.isRekt() &&
                                                                       city.kingdom == coreKingdom))
            .ThenBy(title => title.id)
            .ToList();
    }

    public static KingdomTitle FindEnfeoffableTitle(Empire empire) => FindEnfeoffableTitles(empire)
        // 名号已经封给别人的不再封
        .FirstOrDefault(title => EmpireCraft.Scripts.GeneralSystems.DirectPeerage.Claimant(empire, title) == null);

    // 兼容"分封"诉求等旧调用：返回下一块可封法理的法理首府
    public static City FindEnfeoffableCity(Empire empire, EmpireCore empireCore) =>
        FindEnfeoffableTitle(empire)?.title_capital;

    // 分封人选：地图上够资格的兄弟(按长幼)优先；没有就在族谱里的虚拟兄弟里挑(见 VirtualCandidates)。
    // 这里落成：真要封出去时用(批量分封、分封诉求施行)；只是挑人、发起诉求用 EnfeoffmentCandidatePerson(不落成)
    public static Actor FindEnfeoffmentCandidate(Empire empire) => FindEnfeoffmentCandidate(empire, out _);

    // realized：返回的人是不是这次刚落成的(封不成要并回人口)
    public static Actor FindEnfeoffmentCandidate(Empire empire, out bool realized)
    {
        realized = false;
        Actor actor = OnMapCandidate(empire);
        if (actor != null || !CityPopulationSystem.AbstractPopulationEnabled) return actor;
        // 无小人模式：皇帝的兄弟多半已转为虚拟族人(族谱里在世、但地图上没有单位)。
        // 按族谱先筛，按长幼落成一位够资格的，落成后照实体复核(IsEligibleSibling)，
        // 不合格的当场并回人口、换下一位(以前落成后不合格的留在地图上)
        actor = KinRoster.RealizeFirst(VirtualCandidates(empire).Take(3), candidate => IsEligibleSibling(candidate, empire), 3);
        realized = actor != null;
        return actor;
    }

    // 分封人选(人物视图，不落成)：挑法同 FindEnfeoffmentCandidate
    public static PersonView EnfeoffmentCandidatePerson(Empire empire)
    {
        Actor actor = OnMapCandidate(empire);
        if (actor != null) return PersonView.Of(actor);
        if (!CityPopulationSystem.AbstractPopulationEnabled) return default;
        PersonalClanIdentity person = VirtualCandidates(empire).FirstOrDefault();
        return person == null ? default : PersonView.Of(person);
    }

    // 皇帝的族谱身份(按人认：没有实体的皇帝也有兄弟可封，见 KingdomRulers)
    private static PersonalClanIdentity EmperorIdentity(Empire empire) =>
        empire == null ? null : empire.EmperorPerson.Identity;

    private static Actor OnMapCandidate(Empire empire)
    {
        PersonalClanIdentity emperorIdentity = EmperorIdentity(empire);
        return SpecificClanManager.GetSiblingsWithRelation(emperorIdentity)
            .Select(item => item.Item2)
            .Where(identity => identity != null && IsEligibleSibling(identity._actor, empire))
            .OrderBy(identity => identity.rank)
            .Select(identity => identity._actor)
            .FirstOrDefault();
    }

    // 族谱里够资格的虚拟兄弟(见 VirtualSiblingFit)，长幼为序
    private static IEnumerable<PersonalClanIdentity> VirtualCandidates(Empire empire)
    {
        PersonalClanIdentity emperorIdentity = EmperorIdentity(empire);
        if (emperorIdentity == null) return Enumerable.Empty<PersonalClanIdentity>();
        // 储君的族谱编号循环外取一次(取一次要构造人物视图)
        long heir = empire.CoreKingdom?.GetHeirPerson().Identity?.id ?? -1L;
        return KinRoster.Siblings(emperorIdentity).Where(identity => VirtualSiblingFit(identity, empire, emperorIdentity, heir))
            .OrderBy(identity => identity.rank);
    }

    // 没有实体的兄弟按族谱判分封资格——挑人(VirtualCandidates)、分封诉求续议与施行(TempFac_分封)共用，
    // 与诉求选目标名单(ClaimTargetRules 的 emperor_siblings + enfeoff_eligible)同一口径：成年、可继位、与皇室同一世系、
    // 不是现储君；所在城在本帝国——族谱记的城没了的先算够格(落成时另找城，落成后照实体复核 IsEligibleSibling)。
    // 是不是皇帝的兄弟由调用方保证
    private static bool VirtualSiblingFit(PersonalClanIdentity identity, Empire empire, PersonalClanIdentity emperorIdentity,
        long heirIdentity)
    {
        if (!KinRoster.Available(identity) || emperorIdentity == null || !KinRoster.Adult(identity) ||
            !identity.CanHeir(emperorIdentity) || identity.id == heirIdentity ||
            !SpecificClanManager.SameLineage(identity._specificClan, empire.EmpireSpecificClan)) return false;
        PersonView view = PersonView.Of(identity);
        // 纯数据君主并回后也是族谱人：已是某国之君(含受封之君)、已受虚封的不再封，免得一人兼领几国(同实体版 IsEligibleSibling)
        if (KingdomRulers.IsRuler(view) || HasVirtualEnfeoff(view, empire)) return false;
        return view.City == null || view.Kingdom?.GetEmpire() == empire;
    }

    // 按人判虚封：有实体照实体，没有实体的读他的扩展数据(PersonExtras，并回不卸虚封的纯数据君主、受封者)
    internal static bool HasVirtualEnfeoff(PersonView person, Empire empire)
    {
        if (person.Body != null) return person.Body.HasVirtualEnfeoff(empire);
        if (empire != null && empire.data == null) return false;
        var data = PersonExtras.Get(person.Id);
        return data != null && data.virtual_enfeoff && (empire == null || data.virtual_enfeoff_empire_id == empire.data.id);
    }

    // 分封人选够不够资格(人物视图)：地图上的照实体判(IsEligibleSibling)，虚拟族人按族谱判(VirtualSiblingFit，且是皇帝的兄弟)
    public static bool IsEligibleSibling(PersonView person, Empire empire)
    {
        if (person.Body != null) return IsEligibleSibling(person.Body, empire);
        PersonalClanIdentity emperorIdentity = EmperorIdentity(empire);
        return person.Identity != null && emperorIdentity != null &&
               VirtualSiblingFit(person.Identity, empire, emperorIdentity, empire.CoreKingdom?.GetHeirPerson().Identity?.id ?? -1L) &&
               KinRoster.Siblings(emperorIdentity).Any(sibling => sibling.id == person.Identity.id);
    }

    public static bool IsEligibleSibling(Actor actor, Empire empire)
    {
        if (actor == null || actor.isRekt() || actor.IsRulerPerson() || empire == null || !empire.HasEmperorPerson())
            return false;
        PersonalClanIdentity emperorIdentity = EmperorIdentity(empire);
        PersonalClanIdentity actorIdentity = actor.GetPersonalIdentity();
        if (emperorIdentity == null || actorIdentity == null || !actorIdentity.CanHeir(emperorIdentity)) return false;
        if (!SpecificClanManager.SameLineage(actorIdentity._specificClan, empire.EmpireSpecificClan)) return false;
        if (actor.id == (empire.CoreKingdom?.GetHeir()?.id ?? -1L)) return false;
        if (actor.HasVirtualEnfeoff(empire)) return false;
        if (actor.kingdom?.GetEmpire() != empire) return false;
        return SpecificClanManager.GetSiblingsWithRelation(emperorIdentity)
            .Any(item => item.Item2?.id == actorIdentity.id);
    }

    // 把 actor 分封为附庸国国王；调用方需要自行保证 actor 已经通过 IsEligibleSibling 校验，
    // 这里只重新做一次城池/政体防御性检查(跟 TempFac_分封.Execute 完全一致)。
    public static bool TryEnfeoffActor(Empire empire, Actor actor, int mandateReward = 10)
    {
        if (empire == null || WarBlocks(empire) || RegimeForbids(empire) || !IsEligibleSibling(actor, empire)) return false;
        return GrantTitle(empire, actor, FindEnfeoffableTitle(empire), mandateReward);
    }

    // 按人分封(纯数据君主的世界里受封的兄弟不落成，立国见 KingdomFounding.Found)：有实体的同 TryEnfeoffActor
    public static bool TryEnfeoffPerson(Empire empire, PersonView person, int mandateReward = 10)
    {
        if (person.Body != null) return TryEnfeoffActor(empire, person.Body, mandateReward);
        if (empire == null || WarBlocks(empire) || RegimeForbids(empire) || !IsEligibleSibling(person, empire)) return false;
        return GrantTitle(empire, person, FindEnfeoffableTitle(empire), mandateReward);
    }

    // 把一块法理整块封给 actor 立为成员国(兄弟分封、宗王分兀鲁思共用，见 PartialEnfeoffment)；人选由调用方校验
    internal static bool GrantTitle(Empire empire, Actor actor, KingdomTitle fief, int mandateReward) =>
        actor != null && !actor.isRekt() && GrantTitle(empire, PersonView.Of(actor), fief, mandateReward);

    // styled：封号与封地不同名时另给(晋王治赵)，见 DirectPeerage
    // 按人：受封的人没有实体的按人立国，不落成(见 KingdomFounding.Found)
    internal static bool GrantTitle(Empire empire, PersonView prince, KingdomTitle fief, int mandateReward, string styled = null)
    {
        if (empire == null || !prince.Exists || !prince.Alive || RegimeForbids(empire)) return false;
        Kingdom coreKingdom = empire.CoreKingdom;
        Regime empireRegime = coreKingdom?.GetRegime();
        City city = fief?.title_capital;
        if (empireRegime == null || empireRegime.enfeoff_virtual_only || city == null || IsRealmCapital(city) ||
            city.kingdom != coreKingdom)
        {
            return false;
        }

        City retainedCapital = coreKingdom.capital;
        List<City> grantedCities = fief.getCities().ToList();
        if (grantedCities.Any(other => other == retainedCapital || other?.id == retainedCapital?.id)) return false;
        // 分封：受命立国，不许自立的闸放行(见 SecessionGate)
        Kingdom kingdom = SecessionGate.Sanctioned(() => KingdomFounding.Found(city, prince));
        if (kingdom == null) return false;
        // 整块法理一起封出去：法理首府立国之后，同一法理下仍归核心王国的城市随之划入封国
        foreach (City other in grantedCities)
        {
            if (other == null || other.isRekt() || other == city || other.kingdom != coreKingdom ||
                other == retainedCapital || IsRealmCapital(other) ||
                EmpireCraft.Scripts.GeneralSystems.WartimeCustodySystem.InCustody(other)) continue;
            other.joinAnotherKingdom(kingdom);
        }

        kingdom.SetRegimeType(empireRegime.type);
        kingdom.LoadRegime();
        Regime kingdomRegime = kingdom.GetRegime();
        if (kingdomRegime != null)
        {
            kingdomRegime.SetLeaderSelectMethod(LeaderSelectMethod.Succession);
            kingdomRegime.SetAllowSupportCenterArmy(false);
            kingdomRegime.SetTaxLevel(TaxLevel.Low);
        }
        KingdomTitle title = city.GetTitle();
        if (title?.title_capital == city)
        {
            kingdom.SetMainTitle(title);
            EmpireCraft.Scripts.GeneralSystems.TitleHolders.Grant(kingdom.RulerPerson(), title);
        }
        empire.join(kingdom, pForce: true);
        kingdom.ReconcileMainTitle(title == null ? null : new[] { title });
        empire.SynchronizeLandedLegalTitles(kingdom);
        empire.AddMandate(mandateReward);
        string peerage = styled ?? (title?.data?.name ?? kingdom.data.name) + LM.Get("default_peerages_2");
        // 受封的人眼下有实体(本来在地图上，或没启用纯数据君主的世界里为立国刚落成)：照原样记；没有实体的记进族谱
        PersonView seated = kingdom.RulerPerson();
        Actor body = prince.Body ?? (seated.Body != null && seated.Identity != null && seated.Identity == prince.Identity ? seated.Body : null);
        if (body != null)
        {
            body.CheckSpecificClan(false);
            TranslateHelper.LogPeerageGranted(body, empire, peerage);
        }
        else
        {
            prince.Note(string.Format(LM.Get("personal_history_peerage_granted"), empire.GetEmpireFullName(), peerage),
                relatedActorId: empire.EmperorPerson.Id);
            // 王号记在族谱上(同 PrinceLineage.NoteGrant)
            if (prince.Identity != null) prince.Identity.prince_title = peerage;
        }
        return true;
    }


    // 分割继承法在没有城池可分/政体不支持真实分封(如 enfeoff_virtual_only)时的退路:
    // 数一数有几个兄弟本来"够资格"分到一份(除了缺地之外没有别的理由被排除)，
    // 好让调用方用头衔/俸禄+正统性做补偿，而不是直接假装分割继承法没发生。
    public static int CountCompensableSiblings(Empire empire)
    {
        PersonalClanIdentity emperorIdentity = EmperorIdentity(empire);
        if (emperorIdentity == null) return 0;
        // 连虚拟族人一起数(纯净地图下兄弟多不在地图上，以前补偿几乎总是 0)；只是计数，不落成
        return KinRoster.Siblings(emperorIdentity).Count(identity => KinRoster.Counts(identity,
            person => person.CanHeir(emperorIdentity) && person.age >= KinRoster.AdultAge &&
                      SpecificClanManager.SameLineage(person._specificClan, empire.EmpireSpecificClan) &&
                      KinRoster.KingdomOf(person)?.GetEmpire() == empire,
            actor => IsEligibleSibling(actor, empire)));
    }

    // 兀鲁思(用户 2026-10-17 转群友"游牧太强了几乎不会分封"，选"汗死诸子分兀鲁思")：游牧政体的大汗死了、
    // 汗国的核心有 UlusMinCities 座城以上，新汗的兄弟(先汗诸子)各分一块法理做兀鲁思(成员国)，同分割继承法；
    // 打仗时等停了再分(见 Empire.update)。大汗弱时兀鲁思可以自立(见 kingdom_allow_independent)。
    // 门槛 8 → 5 城(用户 2026-10-21 选"游牧雄主死后真分裂"：小些的汗国汗死也分兀鲁思，诸子各据一方)
    // → 8 城(同日玩家反馈"帝国容易突然碎一地"，用户选回调：五城的小汗国也分，雄主一死新分的兀鲁思又成批自立)
    public const int UlusMinCities = 8;

    // 要游牧政体、且是真游牧(本国文化带 nomad 特性或水土整国游牧化，见 KingdomExtension.IsTrueNomad；用户 2026-10-21 选)：
    // 以前只看政体，阿兹特克、奥吉布瓦这类挂在游牧线、并不游牧的文化也分兀鲁思；征服王朝从俗改了政体的照旧不算
    public static bool UlusPartition(Empire empire) =>
        empire?.CoreKingdom?.GetRegime()?.type == RegimeType.YouMu &&
        EmpireCraft.Scripts.GameClassExtensions.KingdomExtension.IsTrueNomad(empire.CoreKingdom) &&
        empire.CoreKingdom.countCities() >= UlusMinCities;

    // 新皇帝即位(不论是立储继承、选举还是拥立)时由 KingdomPatch 的 setKing 补丁调用：
    //   · 分割继承法、游牧兀鲁思：诸子分封；
    //   · 本文化已施行「分封建国」且尚未「削藩」：先君一死，新君的兄弟按法理裂土受封。
    // 政体只能虚封(如律令制)或已无法理可分时，按兄弟人数给正统性补偿。
    public static void OnEmperorSucceeded(Empire empire)
    {
        Kingdom coreKingdom = empire?.CoreKingdom;
        if (coreKingdom == null || coreKingdom.isRekt() || !empire.HasEmperorPerson()) return;
        empire.data.succession_enfeoff_pending = false;
        bool divisionLaw = coreKingdom.GetSuccessionLaw() == SuccessionLawType.分割继承法 || UlusPartition(empire);
        bool enfeoffmentEnacted =
            InstitutionSystem.HasFeature(empire, InstitutionFeatures.SiblingEnfeoffment) &&
            !InstitutionSystem.HasFeature(empire, InstitutionFeatures.SiblingEnfeoffmentAbolished);
        if (!divisionLaw && !enfeoffmentEnacted) return;
        if (WarBlocks(empire))
        {
            empire.data.succession_enfeoff_pending = true;
            return;
        }

        int enfeoffed = EnfeoffAllEligibleSiblings(empire);
        if (enfeoffed > 0) return;
        int compensable = CountCompensableSiblings(empire);
        if (compensable > 0) empire.AddMandate(Math.Min(compensable, 3) * 3);
    }

    public static void ResumeSuccessionEnfeoff(Empire empire)
    {
        if (empire?.data?.succession_enfeoff_pending == true && !WarBlocks(empire))
            OnEmperorSucceeded(empire);
    }

    // 分割继承法专用:一次继承事件里把新君的所有合法兄弟依次分封为附庸国，而不是像
    // TempFac_分封 那样按周期一次只分封一个。每分封成功一人，该兄弟自身就不再满足
    // IsEligibleSibling(变成 isKing())，循环靠这个天然终止；没有可分封的城池/候选人时同样终止。
    public static int EnfeoffAllEligibleSiblings(Empire empire, int mandateRewardPerHeir = 5)
    {
        int enfeoffedCount = 0;
        Kingdom coreKingdom = empire?.CoreKingdom;
        Regime empireRegime = coreKingdom?.GetRegime();
        if (empireRegime == null || empireRegime.enfeoff_virtual_only) return 0;

        Actor candidate;
        bool realized = false;
        // 先看还有没有可封的法理：没有就不找人(找人会把虚拟兄弟落成，封不出去又留在地图上)
        while (FindEnfeoffableTitle(empire) != null && (candidate = FindEnfeoffmentCandidate(empire, out realized)) != null)
        {
            if (!TryEnfeoffActor(empire, candidate, mandateRewardPerHeir))
            {
                // 封不成：这次刚落成的并回人口
                if (realized) VirtualGenealogySystem.Unrealize(candidate);
                break;
            }
            enfeoffedCount++;
        }
        return enfeoffedCount;
    }
}
