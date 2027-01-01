using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 易俗改制(如北魏孝文帝改革)：国家的文化与治下多数百姓不同时，君主改从百姓之俗——
//   · 条件：都城的主流文化与国家文化(征服王朝看统治族群的文化)不同，且是治下过半城市的主流文化
//     (帝国核心按全帝国的城市算)；征服王朝还要这个文化就是它采用的制度文化；
//   · 国家文化、法理文化(未锁定、未开固定法理文化时)改为这个文化，政体随之改为该文化的政体
//     (帝国核心由制度系统重算)；征服王朝融合一步到位；
//   · 王族与旧俗出身的在任官员改从新俗；宗族本非这个文化的，整支改用新文化的姓氏(改姓)；
//   · 只改这次改俗涉及的国家(本国；帝国核心连同各成员国，见 ScopeOf)里的族人：宗族、世系跨国的，别国的族人(连在位的君主)不动，
//     这次要改的那一支有族人在别国的，先分成两支、只改本国这一支(见 Detach)，与本国无关的同宗分支不动——以前按整个宗族、整个世系改
//     (玩家："我给精灵帝国改文化，结果华夏皇帝变成西方文化了"，用户 2026-10-27 转：精灵国有官员与华夏皇族同宗)；
//   · 旧俗为主的城市一时不安。
// 只有游牧(国家文化、征服王朝的统治族群文化是游牧政体的文化)走这条决议(玩家："那么大一个游牧汗国直接变成法兰克了"
// "能不能让别的文化不要参与改朝换代"；用户 2026-10-17："除了游牧，游牧的改朝换代是决议不是自动的")；
// 别的文化不易俗，治下百姓的文化由同化、教化慢慢改。神力强制改俗(Force)不受此限。
public static class CultureReformSystem
{
    public const string Plot = "kingdom_culture_reform";
    // 旧俗为主的城市一次性掉的稳定度
    private const float OldCustomShock = 15f;
    // 一次改制最多给多少个官员宗族改姓(王族不算在内)
    private const int MaxRenamedClans = 32;

    public static bool CanReform(Actor actor) =>
        actor?.kingdom != null && KingdomRulers.IsRulerOf(PersonView.Of(actor), actor.kingdom) && FindCandidate(actor.kingdom, out _, out _);

    public static bool FindCandidate(Kingdom kingdom, out string target, out string previous)
    {
        target = previous = null;
        if (kingdom?.data == null || kingdom.isRekt() || !kingdom.HasRulerPerson() || AncientWarfareCompatibility.Owns(kingdom) ||
            JimiSystem.IsJimiAdministration(kingdom) || CultureService.IsProtectorateGeneralTitle(kingdom.GetMainTitle()))
            return false;
        Empire empire = kingdom.GetEmpire();
        bool core = empire?.data != null && empire.CoreKingdom == kingdom && !empire.IsArchived() && !empire.isRekt();
        bool composite = core && CompositeEmpireService.IsComposite(empire);
        previous = composite ? CompositeEmpireService.GetRulingCulture(empire) : CultureService.GetRealmCulture(kingdom);
        if (!CompositeEmpireService.IsNomadicCulture(previous)) return false;
        City capital = kingdom.RulerPerson().City ?? kingdom.capital;
        if (capital?.data == null || capital.isRekt() || capital.kingdom != kingdom) return false;
        string local = CultureService.GetMainCulture(capital);
        if (!CultureService.IsValidCulture(local) || string.Equals(local, previous, StringComparison.Ordinal)) return false;
        if (composite && !string.Equals(local, CompositeEmpireService.GetInstitutionalCulture(empire), StringComparison.Ordinal))
            return false;
        // 征服王朝要已走上从俗之路(见 CompositeEmpireService.GetRoute)：分治、兼用的不易俗
        if (composite && CompositeEmpireService.GetRoute(empire) != CompositeEmpireService.RouteAdopt) return false;
        int total = 0, same = 0;
        foreach (City city in RealmCities(kingdom, core ? empire : null))
        {
            total++;
            if (string.Equals(CultureService.GetMainCulture(city), local, StringComparison.Ordinal)) same++;
        }
        if (total == 0 || same * 2 <= total) return false;
        target = local;
        return true;
    }

    private static IEnumerable<City> RealmCities(Kingdom kingdom, Empire empire)
    {
        IEnumerable<Kingdom> kingdoms = empire?.kingdoms_list != null ? empire.kingdoms_list : new List<Kingdom> { kingdom };
        foreach (Kingdom member in kingdoms)
        {
            if (member?.cities == null || member.isRekt()) continue;
            foreach (City city in member.cities)
                if (city?.data != null && !city.isRekt()) yield return city;
        }
    }

    public static bool Enact(Actor king)
    {
        Kingdom kingdom = king?.kingdom;
        if (kingdom == null || !KingdomRulers.IsRulerOf(PersonView.Of(king), kingdom) ||
            !FindCandidate(kingdom, out string target, out string previous)) return false;
        return Apply(kingdom, king, target, previous, false);
    }

    // 神力易俗(见 GodPowers/CityCulturePower)：本国最后一座城改了文化，国家连同政体、制度当即改从新俗——不看条件，
    // 法理文化锁定、固定法理文化也照改
    public static bool Force(Kingdom kingdom, string target)
    {
        if (kingdom?.data == null || kingdom.isRekt() || !CultureService.IsValidCulture(target)) return false;
        Empire empire = kingdom.GetEmpire();
        bool core = empire?.data != null && empire.CoreKingdom == kingdom && !empire.IsArchived() && !empire.isRekt();
        string previous = core && CompositeEmpireService.IsComposite(empire)
            ? CompositeEmpireService.GetRulingCulture(empire) : CultureService.GetRealmCulture(kingdom);
        if (string.Equals(previous, target, StringComparison.Ordinal)) return false;
        // 君主本人随新俗、王族改姓要实体：纯数据君主这时才落成，办完并回(见 KingdomRulerSummon)
        Actor king = KingdomRulerSummon.Take(kingdom, null, out bool fresh);
        try
        {
            return Apply(kingdom, king, target, previous, true);
        }
        finally
        {
            KingdomRulerSummon.Release(king, fresh);
        }
    }

    private static bool Apply(Kingdom kingdom, Actor king, string target, string previous, bool force)
    {
        Empire empire = kingdom.GetEmpire();
        bool core = empire?.data != null && empire.CoreKingdom == kingdom;
        bool composite = core && CompositeEmpireService.IsComposite(empire);
        RegimeType? before = kingdom.GetRegime()?.type;
        // 旧制犹存(见 LegacyInstitutionSystem)：先取下改俗前现用的制度文化(帝国核心下面要先改帝国的文化)；
        // 神力改俗连制度一并改，征服王朝另有制度文化之分，都不留旧制
        string previousInstitution = LegacyInstitutionSystem.CurrentInstitutionCulture(kingdom);
        bool allowLegacy = !force && !composite;

        // 王族的宗族出身要在改俗之前看(改完君主本人就是新文化了)
        SpecificClan royal = king?.GetSpecificClan();
        bool renameRoyal = king != null && ForeignOrigin(royal, CultureService.GetActorCulture(king), target);

        // 法理带着国家文化一起改(见 CultureService.RefreshCultureDependents)：这一步的旧制存废留给下面的易俗定，不按法理同化定
        KingdomTitle title = kingdom.GetMainTitle();
        if (title?.data != null && (force || !title.data.culture_locked && !CultureService.IsFixedDeJureCultureEnabled()))
            LegacyInstitutionSystem.Deferred(kingdom, () => CultureService.ConvertTitleCulture(title, target));
        if (composite) CompositeEmpireService.CompleteByReform(empire);
        // 帝国不再按开国族群的文化算征服王朝(否则"采用中原制度"会把统治文化改回去)；
        // 帝国核心的默认文化(没锁定的)、统治文化也换成新文化——以前只改国家，制度、天下、同化目标仍按旧文化
        else if (core)
        {
            empire.data.conquest_founder_culture = target;
            EmpireCore empireCore = EmpireCoreManager.Get(empire);
            if (empireCore != null && !empireCore.culture_locked && !CultureService.IsFixedDeJureCultureEnabled())
                CultureNames.SetCoreCulture(empireCore, target);
            empire.data.ruling_culture = target;
            InstitutionSystem.ForgetRulingMajority(empire);
        }
        // 新文化落后时政体、制度照旧(帝国核心由 ResyncCulture 按旧制所属的文化重算，同样不动)
        CultureService.SetRealmCulture(kingdom, target, updatePoliticalSystem: !core, allowLegacyInstitutions: allowLegacy,
            previousInstitutionCulture: previousInstitution, activeReform: true);
        if (core) InstitutionSystem.ResyncCulture(empire);

        Culture native = string.Equals(CulturePatch.GetInjectedCultureName(kingdom.culture), target, StringComparison.Ordinal)
            ? kingdom.culture
            : CultureService.GetNativeCultureObject(target);
        var taken = new HashSet<string>(SpecificClanManager._specificClans.Where(c => c != null && !string.IsNullOrWhiteSpace(c.name))
            .Select(c => c.name), StringComparer.Ordinal);
        HashSet<Kingdom> scope = ScopeOf(kingdom);
        string royalSurname = null;
        if (royal != null && renameRoyal) royalSurname = RenameLineage(royal, target, native, taken, king.getID(), scope);
        else if (royal != null) Convert(royal, target, native, null, scope, home: true);
        else if (king != null) Convert(king, target, native, null);
        ConvertOfficials(kingdom, previous, target, native, taken, royal, scope);

        foreach (City city in kingdom.cities ?? new List<City>())
        {
            if (city?.data == null || city.isRekt() ||
                !string.Equals(CultureService.GetMainCulture(city), previous, StringComparison.Ordinal)) continue;
            CityStabilityData state = CityStabilitySystem.State(city);
            if (state != null) state.stability = Math.Max(0f, state.stability - OldCustomShock);
        }
        if (kingdom.GetRegime()?.type != before) EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(kingdom);
        TranslateHelper.LogCultureReform(kingdom, core ? empire : null, king, target, royalSurname);
        // 新文化落后、旧制犹存的，接着易俗记一笔"改从某之俗，仍沿某之制"
        LegacyInstitutionSystem.AnnounceReform(kingdom, target);
        LogService.LogInfo($"[EmpireCraft][易俗改制] {kingdom.GetKingdomName()} {previous} -> {target}，政体 {before} -> {kingdom.GetRegime()?.type}，王族改姓 {royalSurname ?? "(不改)"}");
        return true;
    }

    // 一键易俗(见 RealmCultureSystem)：君主一家与在任官员，不论原来是什么文化，一律改从 target——
    // 宗族本非同一文化圈的整支改姓(同 Apply)；返回王族的新姓(没改姓为空)。scope：这次易俗的各国(举朝为整个帝国)，空则只本国
    public static string ConvertRulers(Kingdom kingdom, string target, IEnumerable<Kingdom> scope = null)
    {
        if (kingdom?.data == null || kingdom.isRekt() || !CultureService.IsValidCulture(target)) return null;
        // 君主本人改从新俗、王族改姓要实体：纯数据君主这时才落成，办完并回(见 KingdomRulerSummon)
        Actor king = KingdomRulerSummon.Take(kingdom, null, out bool fresh);
        try
        {
            return ConvertRulers(kingdom, target, scope, king);
        }
        finally
        {
            KingdomRulerSummon.Release(king, fresh);
        }
    }

    private static string ConvertRulers(Kingdom kingdom, string target, IEnumerable<Kingdom> scope, Actor king)
    {
        var within = new HashSet<Kingdom>(scope ?? Enumerable.Empty<Kingdom>()) { kingdom };
        Culture native = string.Equals(CulturePatch.GetInjectedCultureName(kingdom.culture), target, StringComparison.Ordinal)
            ? kingdom.culture
            : CultureService.GetNativeCultureObject(target);
        var taken = new HashSet<string>(SpecificClanManager._specificClans.Where(c => c != null && !string.IsNullOrWhiteSpace(c.name))
            .Select(c => c.name), StringComparer.Ordinal);
        var done = new HashSet<long>();
        string royalSurname = null;
        if (king != null && !string.Equals(CultureService.GetActorCulture(king), target, StringComparison.Ordinal))
        {
            SpecificClan royal = king.GetSpecificClan();
            if (royal == null) Convert(king, target, native, null);
            else
            {
                done.Add(Root(royal).id);
                if (ForeignOrigin(royal, CultureService.GetActorCulture(king), target))
                    royalSurname = RenameLineage(royal, target, native, taken, king.getID(), within);
                else Convert(royal, target, native, null, within, home: true);
            }
        }
        foreach (PersonView person in Officials(kingdom))
        {
            string culture = CultureService.GetPersonCulture(person);
            if (string.Equals(culture, target, StringComparison.Ordinal)) continue;
            SpecificClan clan = person.Identity?._specificClan;
            if (clan == null)
            {
                if (person.Body != null) Convert(person.Body, target, native, null);
                continue;
            }
            if (!done.Add(Root(clan).id)) continue;
            if (done.Count <= MaxRenamedClans + 1 && ForeignOrigin(clan, culture, target))
                RenameLineage(clan, target, native, taken, person.Id, within);
            else Convert(clan, target, native, null, within, home: true);
        }
        return royalSurname;
    }

    // 游牧出身的王族(见 AiRulerNames)：始祖是游牧一系的；记不清始祖的看国家、征服王朝的统治族群
    public static bool NomadHouse(Kingdom kingdom)
    {
        SpecificClan royal = kingdom?.RulerPerson().Identity?._specificClan;
        if (royal == null) return false;
        string origin = SpecificClanManager.getPerson(Root(royal).founder)?.culture;
        if (!CultureService.IsValidCulture(origin))
            origin = kingdom.IsEmpire() ? CompositeEmpireService.GetRulingCulture(kingdom.GetEmpire()) : CultureService.GetRealmCulture(kingdom);
        return CompositeEmpireService.IsNomadicCulture(origin);
    }

    // 族人散在别国的不整支改姓(见类头)
    public static bool RoyalAtHome(Kingdom kingdom) => kingdom?.RulerPerson().Identity?._specificClan is { } royal && !Spans(royal, ScopeOf(kingdom));

    // 王族自己改姓，风俗不动：同一世系同姓、没有族人在别国的各支一起改。返回原来的姓，没改成为空
    public static string RenameRoyal(Kingdom kingdom, string surname)
    {
        SpecificClan royal = kingdom?.RulerPerson().Identity?._specificClan;
        if (royal == null || string.IsNullOrWhiteSpace(surname) || royal.name == surname || !RoyalAtHome(kingdom)) return null;
        HashSet<Kingdom> scope = ScopeOf(kingdom);
        string old = royal.name;
        long root = Root(royal).id;
        CompanyRealm realm = CompanyRealm.Of(kingdom);
        foreach (SpecificClan branch in SpecificClanManager._specificClans.ToList())
            if (branch == royal || branch != null && string.Equals(branch.name, old, StringComparison.Ordinal) && Root(branch).id == root && Touches(branch, scope) && !Spans(branch, scope))
            {
                // 族谱记下本姓(见 LineageBook)
                LineageBook.NoteSurnameChange(branch, surname, LineageBook.Reform, realm);
                SurnameInheritanceSystem.RenameClan(branch, surname);
            }
        return old;
    }

    // 宗族本非目标文化：看始祖记下的文化，没有记录就看这个人原来的文化。
    // 同一文化圈(制度线相同，如华夏、山海)里改俗只改风俗不改姓——以前只比文化名，汉朝改从山海之俗，
    // 刘氏皇族整支改姓"彤鱼"(玩家反馈 2026-10-16)。改姓只留给跨文化圈的(如鲜卑拓跋改从华夏之俗改姓元)
    private static bool ForeignOrigin(SpecificClan clan, string fallback, string target)
    {
        string origin = clan != null ? SpecificClanManager.getPerson(clan.founder)?.culture : null;
        if (!CultureService.IsValidCulture(origin)) origin = fallback;
        return CultureService.IsValidCulture(origin) && !string.Equals(origin, target, StringComparison.Ordinal) &&
               !SurnameInheritanceSystem.SameSphere(origin, target);
    }

    // 本国在任官员：地图上的，加上官职表里没有实体的(纯净地图下官员多是纯数据，以前漏掉，改俗时谁家也不改姓)
    private static List<PersonView> Officials(Kingdom kingdom)
    {
        List<PersonView> result = kingdom.units.Where(actor => actor?.data != null && !actor.isRekt() && actor.IsOnOffice()).Select(PersonView.Of).ToList();
        result.AddRange(FactionPeople.VirtualHolders(kingdom.GetEmpire()).Where(person => person.Kingdom == kingdom));
        return result;
    }

    // 旧俗出身的在任官员改从新俗；宗族本非新文化的，各家按机会整支改姓
    private static void ConvertOfficials(Kingdom kingdom, string previous, string target, Culture native, HashSet<string> taken,
        SpecificClan royal, HashSet<Kingdom> scope)
    {
        var done = new HashSet<long>();
        if (royal != null) done.Add(Root(royal).id);
        foreach (PersonView person in Officials(kingdom))
        {
            if (!string.Equals(CultureService.GetPersonCulture(person), previous, StringComparison.Ordinal)) continue;
            SpecificClan clan = person.Identity?._specificClan;
            if (clan == null)
            {
                if (person.Body != null) Convert(person.Body, target, native, null);
                continue;
            }
            if (!done.Add(Root(clan).id)) continue;
            // 各家自己定改不改姓，不改姓的只改风俗
            if (done.Count <= MaxRenamedClans + 1 && ForeignOrigin(clan, previous, target) &&
                UnityEngine.Random.value < GenealogyRules.Config.register.reform_house)
                RenameLineage(clan, target, native, taken, person.Id, scope);
            else Convert(clan, target, native, null, scope, home: true);
        }
    }

    // 这次改俗涉及的国家：本国；是帝国核心的连同各成员国(宗室封国随帝室一起改)
    private static HashSet<Kingdom> ScopeOf(Kingdom kingdom)
    {
        var scope = new HashSet<Kingdom> { kingdom };
        Empire empire = kingdom.GetEmpire();
        if (empire?.kingdoms_list != null && empire.CoreKingdom == kingdom && !empire.isRekt() && !empire.IsArchived())
            foreach (Kingdom member in empire.kingdoms_list)
                if (member?.data != null && !member.isRekt()) scope.Add(member);
        return scope;
    }

    // 族人在哪一国：有实体看实体，虚拟族人看族谱记的城；不明的为空
    private static Kingdom KingdomOf(PersonalClanIdentity person)
    {
        if (person == null) return null;
        if (person.is_virtual)
        {
            City city = person.virtual_city_id > 0 ? World.world.cities.get(person.virtual_city_id) : null;
            return city?.data != null && !city.isRekt() ? city.kingdom : null;
        }
        Actor actor = person._actor;
        return actor?.data != null && !actor.isRekt() ? actor.kingdom : null;
    }

    // 这一支有族人在 scope 之外的国家(别国的君主、官员、百姓)
    private static bool Spans(SpecificClan clan, HashSet<Kingdom> scope) =>
        clan.LivingPeople.Any(person => KingdomOf(person) is Kingdom where && !scope.Contains(where));

    // 这一支有族人在 scope 里的国家
    private static bool Touches(SpecificClan clan, HashSet<Kingdom> scope) =>
        clan.LivingPeople.Any(person => KingdomOf(person) is Kingdom where && scope.Contains(where));

    private static SpecificClan Root(SpecificClan clan)
    {
        SpecificClan root = clan;
        for (int depth = 0; depth < 32 && root.parent_clan_id > 0; depth++)
        {
            SpecificClan parent = SpecificClanManager.Get(root.parent_clan_id);
            if (parent == null) break;
            root = parent;
        }
        return root;
    }

    // 一支分在 scope 内外：分成两支，返回本国那一支(分不成为空)。君主在哪边，原宗族留在哪边；两边都没有君主的看人多——
    // 以前有一个族人在别国整支就不改姓，改俗十回有九回见不到改姓(用户 2026-12-24 "游牧汉化改姓也没有")
    private static SpecificClan Detach(SpecificClan clan, HashSet<Kingdom> scope)
    {
        List<PersonalClanIdentity> living = clan.LivingPeople.Where(person => person != null).ToList();
        List<PersonalClanIdentity> outside = living.Where(person => KingdomOf(person) is Kingdom where && !scope.Contains(where)).ToList();
        List<PersonalClanIdentity> inside = living.Where(person => KingdomOf(person) is Kingdom where && scope.Contains(where)).ToList();
        if (outside.Count == 0 || inside.Count == 0) return null;
        static bool Rules(List<PersonalClanIdentity> people) => people.Any(person => KingdomRulers.IsRuler(PersonView.Of(person)));
        bool homeLeaves = !Rules(inside) && (Rules(outside) || outside.Count > inside.Count);
        List<PersonalClanIdentity> leaving = homeLeaves ? inside : outside;
        PersonalClanIdentity elder = leaving.Where(person => person.is_main && !person.is_concubine).OrderBy(person => person.generation)
            .ThenByDescending(person => person.age).FirstOrDefault();
        if (elder == null) return null;
        SpecificClan branch = ClanBranchSystem.SplitOff(clan, leaving, elder, PersonView.Of(elder).City, ClanBranchSystem.ReasonApart);
        return branch == null ? null : homeLeaves ? branch : clan;
    }

    // 外族王朝的王族、朝臣各家改从汉姓(用户 2026-12-24 "游牧汉化改姓也没有""虽说也不是百分百的")：各家自己掷机会(见 GenealogyRules.register)。
    // finished 融合完成那一次；平时每年一回，adopt 从俗的多、兼用的守本俗，多半沿用本姓。从俗、融合完成的连风俗一起改，兼用的只改姓
    public static void Sinicize(Empire empire, string ruling, string target, bool adopt, bool finished)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core?.data == null || core.isRekt() || InstitutionSystem.GetCultureLine(target) != "Huaxia" || SurnameInheritanceSystem.SameSphere(ruling, target)) return;
        GenealogyRules.Register rules = GenealogyRules.Config.register;
        bool Roll(bool royal) => UnityEngine.Random.value < rules.SinicizeChance(royal, adopt, finished);
        // 改过姓的(易俗、赐姓、避祸)不再改
        bool Open(SpecificClan clan) => clan != null && !LineageBook.Renamed(clan) && ForeignOrigin(clan, ruling, target);
        HashSet<Kingdom> scope = ScopeOf(core);
        Culture native = CultureService.GetNativeCultureObject(target);
        HashSet<string> taken = null;
        string Change(SpecificClan clan, long seed) => RenameLineage(clan, target, native, taken ??= Surnames(), seed, scope, customs: adopt || finished);
        var done = new HashSet<long>();
        SpecificClan royal = empire.EmpireSpecificClan ?? core.RulerPerson().Identity?._specificClan;
        if (royal != null)
        {
            done.Add(Root(royal).id);
            string old = royal.name;
            if (Roll(true) && Open(royal) && Change(royal, royal.id) is { } surname)
            {
                string text = string.Format(LM.Get("sinicize_royal_history"), empire.GetEmpireName(), old, surname);
                empire.RecordHistory(directContent: text);
                TranslateHelper.LogMajor(text, core);
                LogService.LogInfo($"[EmpireCraft][汉化改姓] {text}");
            }
        }
        var changed = new List<string>();
        IEnumerable<PersonView> houses = scope.Where(kingdom => kingdom != core && kingdom.HasRulerPerson()).Select(kingdom => kingdom.RulerPerson())
            .Concat(FactionPeople.OfficeHolders(empire));
        foreach (PersonView person in houses.ToList())
        {
            SpecificClan clan = person.Identity?._specificClan;
            if (clan == null || !done.Add(Root(clan).id) || !Roll(false) || !Open(clan)) continue;
            string old = clan.name;
            if (Change(clan, clan.id) is not { } surname) continue;
            changed.Add($"{old}→{surname}");
            if (changed.Count >= MaxRenamedClans) break;
        }
        if (changed.Count == 0) return;
        string list = string.Join(LM.Get("list_separator"), changed.Take(6));
        EventRecorder.Record(empire, string.Format(LM.Get("sinicize_houses_history"), empire.GetEmpireName(), changed.Count, list));
        LogService.LogInfo($"[EmpireCraft][汉化改姓] {empire.GetEmpireName()} {changed.Count}家：{list}");
    }

    // 定居华夏的胡人氏族(内附部落之主、蕃将、胡官、边城豪族)改从汉姓(用户 2027-01-01 "还有氏族汉化改姓"；以前只有外族入主的王朝改)：
    // 各家每年掷机会(见 SteppeContestRules.SurnameChance)，皇族不在此列。连风俗一起改，羁縻之主守本俗、只改姓
    public static void SinicizeSettlers(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        string target = core == null ? null : CultureService.GetRealmCulture(core);
        if (core?.data == null || core.isRekt() || !CultureService.IsValidCulture(target) || InstitutionSystem.GetCultureLine(target) != "Huaxia" ||
            CompositeEmpireService.IsComposite(empire) || IsNomadic(target)) return;
        SteppeContestRules rules = SteppeContestRules.Config;
        HashSet<Kingdom> scope = ScopeOf(core);
        var houses = new List<(SpecificClan clan, City city, bool office, bool jimi)>();
        void Add(PersonView person, bool office, bool jimi)
        {
            if (person.Alive && person.Identity?._specificClan is { } clan) houses.Add((clan, person.City, office, jimi));
        }
        foreach (Kingdom member in scope)
        {
            if (member != core && member.HasRulerPerson())
                Add(member.RulerPerson(), true, JimiSystem.IsJimiAdministration(member) || JimiSystem.IsJimiRegion(member, empire));
            foreach (CorpsData corps in CorpsSystem.Of(member)) Add(CorpsSystem.GeneralView(corps), true, false);
            foreach (City city in member.cities)
                if (city?.data != null && !city.isRekt())
                    foreach (SpecificClan clan in VirtualGenealogySystem.MagnatesOf(city)) houses.Add((clan, city, false, false));
        }
        foreach (PersonView person in FactionPeople.OfficeHolders(empire)) Add(person, true, false);
        long royal = empire.EmpireSpecificClan is { } house ? Root(house).id : -1L;
        Culture native = CultureService.GetNativeCultureObject(target);
        HashSet<string> taken = null;
        var done = new HashSet<long>();
        var changed = new List<string>();
        foreach ((SpecificClan clan, City city, bool office, bool jimi) in houses)
        {
            if (clan == null || LineageBook.Renamed(clan) || !done.Add(Root(clan).id) || Root(clan).id == royal) continue;
            // 本是游牧出身的才算胡人氏族
            string origin = SpecificClanManager.getPerson(clan.founder)?.culture;
            if (!IsNomadic(origin) || !ForeignOrigin(clan, origin, target)) continue;
            float share = city?.data == null || city.isRekt() ? 0f
                : CultureService.GetCityCultureShares(city, initialize: false).TryGetValue(target, out float value) ? value / 100f : 0f;
            if (UnityEngine.Random.value >= rules.SurnameChance(share, office, jimi)) continue;
            string old = clan.name;
            if (RenameLineage(clan, target, native, taken ??= Surnames(), clan.id, scope, customs: !jimi) is not { } surname) continue;
            changed.Add($"{old}→{surname}");
            if (changed.Count >= rules.surname_most) break;
        }
        if (changed.Count == 0) return;
        string list = string.Join(LM.Get("list_separator"), changed);
        EventRecorder.Record(empire, string.Format(LM.Get("steppe_surname_history"), empire.GetEmpireName(), list));
        LogService.LogInfo($"[EmpireCraft][汉化改姓] {empire.GetEmpireName()}治下胡人氏族：{list}");
    }

    private static bool IsNomadic(string culture) => CompositeEmpireService.IsNomadicCulture(culture);

    private static HashSet<string> Surnames() =>
        new(SpecificClanManager._specificClans.Where(clan => clan != null && !string.IsNullOrWhiteSpace(clan.name)).Select(clan => clan.name), StringComparer.Ordinal);

    // 同一世系(同一始祖宗族分出来的)且同姓的各支一起改姓——只限 scope 里的(见类头)：有族人在别国的那一支只改本国族人的风俗、
    // 不改姓，与本国无关的同宗分支不动。返回新姓(一支也没改姓为空)
    private static string RenameLineage(SpecificClan clan, string target, Culture native, HashSet<string> taken, long seed,
        HashSet<Kingdom> scope, bool customs = true)
    {
        string surname = NewSurname(target, native, taken, seed);
        if (string.IsNullOrWhiteSpace(surname))
        {
            if (customs) Convert(clan, target, native, null, scope, home: true);
            return null;
        }
        // 族人分在两国的，先把两边分成两支，再改本国这一支
        if (Spans(clan, scope)) clan = Detach(clan, scope) ?? clan;
        string old = clan.name;
        long root = Root(clan).id;
        bool renamed = false;
        foreach (SpecificClan branch in SpecificClanManager._specificClans.ToList())
        {
            if (branch == null || branch != clan && (!string.Equals(branch.name, old, StringComparison.Ordinal) || Root(branch).id != root))
                continue;
            bool home = branch == clan;
            if (Spans(branch, scope))
            {
                if (customs) Convert(branch, target, native, null, scope, home);
                continue;
            }
            if (!home && !Touches(branch, scope)) continue;
            // 族谱记下本姓(见 LineageBook)
            LineageBook.NoteSurnameChange(branch, surname, LineageBook.Reform, CompanyRealm.Of(scope.FirstOrDefault()));
            if (customs) Convert(branch, target, native, surname, scope, home);
            else SurnameInheritanceSystem.RenameClan(branch, surname);
            branch.name = surname;
            renamed = true;
            if (home) GentrySystem.NoteLineage(branch, "clan_history_lineage_reformed", string.Format(LM.Get("lineage_surname_reformed"), old, surname, target.GetCultureTranslate()));
        }
        if (renamed) SpecificClanManager.SyncAllVanillaClanNames();
        return renamed ? surname : null;
    }

    // 一支族人改从新俗：只改 scope 里的国家的族人；home(这次要改的那一支)所在不明的族人随它改，别的支所在不明的不动
    private static void Convert(SpecificClan clan, string target, Culture native, string surname, HashSet<Kingdom> scope, bool home)
    {
        foreach (PersonalClanIdentity person in clan.LivingPeople)
        {
            Kingdom where = KingdomOf(person);
            if (where != null ? !scope.Contains(where) : !home) continue;
            Actor actor = person._actor;
            if (actor?.data != null && !actor.isRekt())
            {
                Convert(actor, target, native, surname);
                continue;
            }
            person.culture = target;
            // 人物表记的原版文化也改(没有实体的城主靠它带城的文化，见 CityLeaderBonus.SetCulture；日后落成也随新俗)
            CityLeaderBonus.SetCulture(PersonView.Of(person), native);
            if (string.IsNullOrWhiteSpace(surname)) continue;
            person.surname = surname;
            person.name = string.IsNullOrWhiteSpace(person.given_name) ? person.name
                : OverallHelperFunc.JoinPersonName(target, surname, person.given_name);
        }
    }

    private static void Convert(Actor actor, string target, Culture native, string surname)
    {
        if (native != null && actor.culture != native) actor.setCulture(native);
        PersonalClanIdentity identity = actor.GetPersonalIdentity();
        if (identity != null) identity.culture = target;
        Name name = actor.GetModName();
        if (name == null) return;
        if (!string.IsNullOrWhiteSpace(surname))
        {
            name.familyName = surname;
            if (actor.hasClan()) actor.clan.data.name = OverallHelperFunc.JoinNameParts(surname, LM.Get("Clan"));
        }
        name.SetName(actor);
    }

    // 按新文化的宗族词库取一个姓；尽量不与现有宗族重名
    internal static string NewSurname(string culture, Culture native, HashSet<string> taken, long seed)
    {
        int pos = OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture, out Setting setting) && setting?.Clan != null
            ? setting.Clan.name_pos
            : 0;
        string clanWord = LM.Get("Clan");
        string fallback = null;
        for (int i = 0; i < 12; i++)
        {
            string generated = CultureService.GenerateCulturalName(MetaType.Clan, seed + i * 7919L, culture) ??
                               CulturePatch.GetOnomasticDataSafe(native, MetaType.Clan)?.generateName();
            string[] parts = (generated ?? "").SplitNameParts();
            if (parts.Length == 0) continue;
            string surname = parts[pos >= 0 && pos < parts.Length ? pos : 0];
            if (string.IsNullOrWhiteSpace(surname) || surname == clanWord) continue;
            fallback ??= surname;
            if (taken.Add(surname)) return surname;
        }
        return fallback;
    }
}
