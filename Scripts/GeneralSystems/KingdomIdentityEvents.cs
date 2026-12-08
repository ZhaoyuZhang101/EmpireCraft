using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;
using Random = UnityEngine.Random;

namespace EmpireCraft.Scripts.GeneralSystems;

// 国家文教年结(第 7 期 7.2，用户 2026-12-02 "改成模组按国家年结自己触发，所有模式都这样，不再走原版谋划")：
// 原版写书、新文化、文化分裂、宗教分裂、新语言、新宗教、宗教仪式这几项谋划全靠君主、城主实体的 AI 推进，
// 君主城主改纯数据后就停了。原版这几项谋划一律关掉(见 VanillaIdentitySystem.BlocksPlot)，改由这里每年按国家掷骰，不要发起人：
//   · 新语言：国家没有语言、主种族会言语——先沿用君主的、都城的、本种族已有的语言(模组不反复派生语言，见 VanillaIdentitySystem)，
//     没有可沿用的每年 GapChance 由创立者创制一门；国中没有语言的城一并用上；
//   · 新文化：国家没有文化、主种族有记忆——有模组文化的先接回它的原版文化对象、再看君主的、都城的，都没有的每年 GapChance 形成一支；
//   · 文化分化(原版的文化分裂)：国家文化立了 SplitMinYears 年以上、人口 SplitMinPeople 以上、没有"守旧"特质、不是本国立的、
//     SplitCooldownYears 年内没分出过；国中有奉这文化的离心之城(政令控制力不到 SplitControl，或主种族与国家不同；不是都城)、
//     城的主流文化没锁定(固定法理文化、法理锁定)，每年 SplitChance。新文化照母文化改造名库、抄特质，城与城中人改奉；
//     模组文化不变(同一模组文化下的原版分支，见 CulturePatch.clone_culture_name)；
//   · 宗教分立(原版的宗教分裂)：同上看国教的教龄、信众；教会、伊斯兰另有大分裂、改革、什叶派(见 ReligionSchismSystem 等)，这里不分，
//     圣地不分。分出的宗教记母宗教(不算地方教会，不被并入正教)、天下与类型随母宗教，以本城为中心，名"某城某教"；
//   · 新宗教：只在有小人时(无小人时按背景人口立教，见 BackgroundReligionSystem、NativeFaithSystem)——国家与都城都无宗教、
//     有文化与语言、主种族有记忆、文化人口 ReligionMinPeople 以上、本天下还没有本土大教、到了立教的时代(同原版谋划的拦法，见 PlotAssetPatch)，
//     每年 ReligionChance 在都城立教；
//   · 写书：每年 BookChance，君主(不在藏书之城就换城主、无小人时请一位读书人)写一本(书种、书名照原版与模组的写书补丁)；
//     士人著述另见 LandmarkBookSystem；
//   · 宗教仪式：世界法则"宗教仪式"开着、国教有带仪式的教义，每年 RiteChance 举行一项(按原版权重挑眼下办得成的)：
//     敌城的天灾、召唤、疯狂、迟缓、煽动叛乱(照模组的举教起事，城的稳定要低于起事线、叛乱法则开着)，本城的咖啡、本国的护盾；
//     盖亚之约没开时照原版按国教的变形教义在全图随机一块陆地上改一片地貌。纯净地图下不召唤(召来的都是地图上的实体)。
// 古战模组的国家不进年结，照原版走那几项谋划(见 VanillaIdentitySystem)。
// 新文化、文化分化、宗教分立、新宗教、宗教仪式进世界日志与史书(LogEventMessage)，新语言、写书只进世界日志(LogEventOnly)；
// 原版谋划办成时只记世界统计(创立数、写书数)，那些在原版建文化、语言、宗教、书的函数里照记。
// 原版建这几样都要一个实体当创立者(取名、记创立者、按他脚下的地貌给特质)，见 Founder；为这件事请来落成的读书人没用上当场并回人口。
public static class KingdomIdentityEvents
{
    public const float GapChance = 0.5f;
    public const int SplitMinYears = 300, SplitMinPeople = 1000, SplitCooldownYears = 100;
    public const float SplitControl = 0.4f, SplitChance = 0.005f;
    public const int ReligionMinPeople = 50;
    public const float ReligionChance = 0.05f;
    public const float BookChance = 0.04f;
    public const float RiteChance = 0.02f;

    // 原版的宗教仪式(PlotsLibrary.addMagicRites；氏族飞升另由 VanillaIdentitySystem 关掉不补)
    public static readonly string[] Rites =
    {
        "summon_meteor_rain", "summon_earthquake", "summon_thunderstorm", "summon_stormfront", "summon_hellstorm",
        "summon_demons", "summon_angles", "summon_skeletons", "summon_living_plants",
        "big_cast_coffee", "big_cast_bubble_shield", "big_cast_madness", "big_cast_slowness", "cause_rebellion"
    };

    private static readonly HashSet<string> RiteSet = new(Rites, StringComparer.Ordinal);

    // 召唤：召来的都是地图上的实体，纯净地图下不办
    private static readonly HashSet<string> Summons = new(StringComparer.Ordinal)
        { "summon_demons", "summon_angles", "summon_skeletons", "summon_living_plants" };

    // 到期后把国家排成队，每次至多用 ScanBudgetMs 毫秒，没算完的下一轮接着算(同 HarshRuleSystem)
    private const long ScanBudgetMs = 3;
    private static readonly Queue<Kingdom> ScanQueue = new();
    private static double _lastScan = -1d;
    private static int _languages, _cultures, _splits, _schisms, _religions, _books, _rites;

    #region 年结

    // 换世界、读档时清(见 SaveManagerPatch.ClearRuntimeState)：进了世界满一年才结第一次
    public static void ResetWorldState()
    {
        ScanQueue.Clear();
        _lastScan = -1d;
        _languages = _cultures = _splits = _schisms = _religions = _books = _rites = 0;
    }

    public static void TryYearlyScan()
    {
        if (World.world?.kingdoms == null || ModClass.IS_CLEAR) return;
        double now = World.world.getCurWorldTime();
        if (_lastScan < 0d || now < _lastScan)
        {
            _lastScan = now;
            ScanQueue.Clear();
            return;
        }
        if (ScanQueue.Count == 0)
        {
            if (Date.getYearsSince(_lastScan) < 1) return;
            _lastScan = now;
            Flush();
            foreach (Kingdom kingdom in World.world.kingdoms.ToList()) ScanQueue.Enqueue(kingdom);
        }
        var budget = Stopwatch.StartNew();
        while (ScanQueue.Count > 0 && budget.ElapsedMilliseconds < ScanBudgetMs)
        {
            Kingdom kingdom = ScanQueue.Dequeue();
            if (!Valid(kingdom)) continue;
            try
            {
                Update(kingdom);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft] 国家文教年结失败({kingdom.name}): {exception.Message}");
            }
        }
    }

    // 古战模组的国家照原版(那几项原版谋划对它的人照开，见 VanillaIdentitySystem)
    private static bool Valid(Kingdom kingdom) =>
        kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && kingdom.isCiv() && kingdom.hasCities() &&
        !Compatibility.AncientWarfareCompatibility.Owns(kingdom);

    private static void Update(Kingdom kingdom)
    {
        FillLanguage(kingdom);
        FillCulture(kingdom);
        if (!BackgroundReligionSystem.Active) TryFoundReligion(kingdom);
        if (!TrySplitCulture(kingdom)) TrySplitReligion(kingdom);
        TryRite(kingdom);
        TryBook(kingdom);
    }

    private static void Flush()
    {
        if (_languages + _cultures + _splits + _schisms + _religions + _books + _rites > 0)
            LogService.LogInfo($"[EmpireCraft][文教] 上年：新语言 {_languages}、新文化 {_cultures}、文化分化 {_splits}、宗教分立 {_schisms}、" +
                               $"新宗教 {_religions}、写书 {_books}、宗教仪式 {_rites}");
        _languages = _cultures = _splits = _schisms = _religions = _books = _rites = 0;
    }

    #endregion

    #region 创立者

    // 原版建文化、语言、宗教、书的函数都要一个实体：本城城主、君主(人在本城)、城里别的成年实体(都要合 accept)，
    // 无小人时从本城人口里请一位读书人落成(用上了照常是普通人，下次并入时回到人口数据里，见 CityPopulationSystem.SpawnScholar)。
    // 请人前先看 mayCall(调用方按本城查好的前提：读书人的文化、语言随本城)；请来的不合 accept 当场并回。
    // spawned：这人是为这件事刚请来的(或刚落成的城主)——后面没办成要交 Discard 并回。
    // 城主(第 4 步已按人认)：纯净地图下多是纯数据人(见 CityLeaders)，仍以城主之名创立——这时落成，合不上 accept 的当场并回。
    // 【第 5 步要处理】君主改纯数据后第二条拿不到实体，要同样落成(用完并回)，或改写创立者字段(Culture/Language/Religion.data.creator_*、书的作者)
    private static Actor Founder(Kingdom kingdom, City city, Func<Actor, bool> accept, out bool spawned, bool mayCall = true)
    {
        spawned = false;
        _summonedLeader = null;
        city ??= kingdom?.capital;
        if (city?.data == null || city.isRekt()) return null;
        Actor leader = CityLeaderSummon.Take(city, actor => Fits(actor, city, accept), out bool fresh);
        if (leader != null)
        {
            spawned = fresh;
            if (fresh) _summonedLeader = leader;
            return leader;
        }
        // 君主(第 5 步按人认，见 KingdomRulers)：有实体照旧；纯数据君主这时落成(落在都城)，合不上的 Take 当场并回，
        // 用上了没办成的同城主一样交 Discard 并回
        Actor ruler = KingdomRulerSummon.Take(kingdom, actor => Fits(actor, city, accept), out bool freshRuler);
        if (ruler != null)
        {
            spawned = freshRuler;
            if (freshRuler) _summonedLeader = ruler;
            return ruler;
        }
        if (city.units != null)
            foreach (Actor actor in city.units)
                if (actor != null && actor.isAdult() && Fits(actor, city, accept)) return actor;
        if (!mayCall || !CityPopulationSystem.AbstractPopulationEnabled) return null;
        Actor scholar = CityPopulationSystem.SpawnScholar(city);
        if (scholar == null) return null;
        if (Fits(scholar, city, accept))
        {
            spawned = true;
            return scholar;
        }
        PersonRef.Release(scholar, true);
        return null;
    }

    private static bool Fits(Actor actor, City city, Func<Actor, bool> accept) => Usable(actor, city) && (accept == null || accept(actor));

    // 为这件事请来的读书人没用上：当场并回人口
    private static void Discard(Actor founder, bool spawned)
    {
        if (founder != null && founder == _summonedLeader) _summonedLeader = null;
        if (spawned && founder?.data != null && !founder.isRekt()) PersonRef.Release(founder, true);
    }

    // 上一次 Founder 为这件事刚落成的城主(不是请来的读书人，也不是地图上本来就有的)
    private static Actor _summonedLeader;

    // 事办成了：刚落成的城主并回人口(城官职照旧留着，见 CityLeaderSummon.Release)。他只是给原版建文化、语言、宗教、书的函数当底子，
    // 不并回的话人在城官职上、月度并入不收他(见 CityPopulationSystem.PureNotable)，从此一直是实体——写书每国每年都有机会，
    // 时间一长各国都城的城主陆续都成了实体，和城主改纯数据的本意相反。创立者的名字原版当场抄进了文化/语言/宗教/书的数据里，不靠实体。
    // 请来的读书人办成后照旧留着(普通人，下次并入时回到人口数据里)；地图上本来就有的人不动
    private static void Settle(Actor founder)
    {
        if (founder == null || founder != _summonedLeader) return;
        _summonedLeader = null;
        if (founder.data != null && !founder.isRekt()) CityLeaderSummon.Release(founder, true);
    }

    private static bool Usable(Actor actor, City city) =>
        actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.asset?.civ == true && actor.subspecies != null &&
        actor.kingdom != null && actor.city == city && !CityPopulationSystem.IsVehicle(actor);

    private static Subspecies MainSubspecies(Kingdom kingdom) =>
        kingdom.getMainSubspecies() ?? kingdom.capital?.getMainSubspecies();

    #endregion

    #region 新语言、新文化

    private static void FillLanguage(Kingdom kingdom)
    {
        if (kingdom.hasLanguage()) return;
        Subspecies subspecies = MainSubspecies(kingdom);
        if (subspecies == null || !subspecies.has_advanced_communication) return;
        // 先沿用：君主的、都城的、本种族已有的
        // (纯数据君主没有实体，不记语言：直接看都城的)
        Actor king = kingdom.RulerBody();
        Language language = king?.data != null && king.isAlive() && king.hasLanguage() ? king.language : null;
        if (language == null && kingdom.capital != null && kingdom.capital.hasLanguage()) language = kingdom.capital.language;
        language ??= VanillaIdentitySystem.ReusableLanguage(kingdom.getSpecies() ?? subspecies.getActorAsset()?.id);
        bool created = false;
        if (language == null)
        {
            if (Random.value >= GapChance) return;
            Actor founder = Founder(kingdom, null, actor => actor.subspecies.has_advanced_communication, out bool spawned);
            if (founder == null) return;
            // 创立者自己有语言的就用他的(同原版新语言谋划：只有没语言的人才创制)
            if (founder.hasLanguage())
            {
                language = founder.language;
                Discard(founder, spawned);
            }
            else
            {
                language = World.world.languages.newLanguage(founder, pAddDefaultTraits: true);
                if (language?.data == null)
                {
                    Discard(founder, spawned);
                    return;
                }
                founder.joinLanguage(language);
                language.forceConvertSameSpeciesAroundUnit(founder);
                created = true;
                Settle(founder);
            }
        }
        kingdom.setLanguage(language);
        foreach (City city in kingdom.cities.ToList())
            if (city?.data != null && !city.isRekt() && !city.hasLanguage()) city.setLanguage(language);
        if (!created) return;
        _languages++;
        TranslateHelper.LogEventOnly(string.Format(LM.Get("identity_new_language"), kingdom.GetKingdomName(), language.name), kingdom);
    }

    private static void FillCulture(Kingdom kingdom)
    {
        if (kingdom.hasCulture()) return;
        Subspecies subspecies = MainSubspecies(kingdom);
        if (subspecies == null || !subspecies.has_advanced_memory) return;
        // 先沿用：有模组文化的接回它的原版文化对象，再看君主的、都城的
        CultureService.SyncVanillaKingdomCulture(kingdom);
        // 君主的文化：有实体看实体，纯数据君主看人物表记的原版文化
        PersonView king = kingdom.RulerPerson();
        Culture kingCulture = king.Body != null ? (king.Body.hasCulture() ? king.Body.culture : null)
            : king.Alive ? CityLeaderBonus.VanillaCulture(king) : null;
        if (!kingdom.hasCulture() && kingCulture != null) kingdom.setCulture(kingCulture);
        if (!kingdom.hasCulture() && kingdom.capital != null && kingdom.capital.hasCulture()) kingdom.setCulture(kingdom.capital.culture);
        bool created = false;
        if (!kingdom.hasCulture())
        {
            if (Random.value >= GapChance) return;
            Actor founder = Founder(kingdom, null, actor => actor.subspecies.has_advanced_memory, out bool spawned);
            if (founder == null) return;
            // 创立者自己有文化的就用他的(同原版新文化谋划：只有没文化的人才创立)
            if (founder.hasCulture())
            {
                kingdom.setCulture(founder.culture);
                Discard(founder, spawned);
            }
            else
            {
                Culture culture = World.world.cultures.newCulture(founder, pAddDefaultTraits: true);
                if (culture?.data == null)
                {
                    Discard(founder, spawned);
                    return;
                }
                founder.setCulture(culture);
                culture.forceConvertSameSpeciesAroundUnit(founder);
                kingdom.setCulture(culture);
                created = true;
                Settle(founder);
            }
        }
        // 国中没有文化的城：先照城的主流文化接回原版文化对象，再用国家的
        bool dirty = false;
        foreach (City city in kingdom.cities.ToList())
        {
            if (city?.data == null || city.isRekt() || city.hasCulture()) continue;
            CultureService.SyncVanillaCityCulture(city);
            if (city.hasCulture()) continue;
            city.culture = kingdom.culture;
            dirty = true;
        }
        if (dirty) World.world.cultures.setDirtyCities();
        if (!created) return;
        _cultures++;
        TranslateHelper.LogEventMessage(string.Format(LM.Get("identity_new_culture"), kingdom.GetKingdomName(), kingdom.culture.name), kingdom);
    }

    #endregion

    #region 新宗教(只在有小人时)

    private static void TryFoundReligion(Kingdom kingdom)
    {
        City capital = kingdom.capital;
        if (kingdom.hasReligion() || capital?.data == null || capital.isRekt() || capital.hasReligion()) return;
        // 君主有宗教的，国教随君主(原版决策"国王把国教改成自己的")，不另立
        PersonView king = kingdom.RulerPerson();
        if (king.Body != null ? king.Body.hasReligion() : king.Alive && CityLeaderBonus.VanillaReligion(king) != null) return;
        if (!kingdom.hasCulture() || !kingdom.hasLanguage()) return;
        Subspecies subspecies = MainSubspecies(kingdom);
        if (subspecies == null || !subspecies.has_advanced_memory) return;
        // 先掷骰再数人(文化人口要汇总全图背景人口)
        if (Random.value >= ReligionChance || kingdom.culture.getPopulationPeople() < ReligionMinPeople) return;
        // 同原版创教谋划：创立者自己还没有宗教；本天下已有本土大教、还没到立教的时代都不立(同原版创教谋划的拦法，见 PlotAssetPatch)
        Actor founder = Founder(kingdom, capital, actor => !actor.hasReligion() && actor.subspecies.has_advanced_memory &&
                                                           !ReligionSphere.BlocksFounding(actor) &&
                                                           NativeFaithSystem.AllowsVanillaFounding(actor), out bool spawned);
        if (founder == null) return;
        Religion religion = World.world.religions.newReligion(founder, pAddDefaultTraits: true);
        if (religion?.data == null)
        {
            Discard(founder, spawned);
            return;
        }
        founder.setReligion(religion);
        religion.forceConvertSameSpeciesAroundUnit(founder);
        religion.SetCity(capital);
        BackgroundReligionSystem.Convert(capital, religion, null);
        if (!kingdom.hasReligion()) kingdom.setReligion(religion);
        _religions++;
        TranslateHelper.LogEventMessage(string.Format(LM.Get("religion_founded_log"), founder.getName(), capital.GetCityName(),
            religion.name), kingdom);
        Settle(founder);
    }

    #endregion

    #region 文化分化、宗教分立

    // 离心之城：不是都城；主种族与国家不同，或政令控制力不到 SplitControl(还没算过控制力的不算)
    private static bool Estranged(City city, Kingdom kingdom, Subspecies main)
    {
        if (city?.data == null || city.isRekt() || city == kingdom.capital) return false;
        Subspecies local = city.getMainSubspecies();
        if (local != null && main != null && local != main) return true;
        return AdministrativeControlSystem.Known(city) && AdministrativeControlSystem.Get(city) < SplitControl;
    }

    private static City PickCity(Kingdom kingdom, Func<City, bool> accept)
    {
        List<City> candidates = kingdom.cities.Where(city => city?.data != null && !city.isRekt() && accept(city)).ToList();
        return candidates.Count == 0 ? null : candidates[Random.Range(0, candidates.Count)];
    }

    // 先掷骰再查条件(人口要汇总全图背景人口、找母文化分出过的要扫全部文化)，几率与先查后掷相同
    private static bool TrySplitCulture(Kingdom kingdom)
    {
        if (Random.value >= SplitChance || !kingdom.hasCulture() || kingdom.cities.Count < 2) return false;
        Culture culture = kingdom.culture;
        if (culture.hasTrait("legacy_keepers") || culture.getAge() < SplitMinYears ||
            culture.data.creator_kingdom_id == kingdom.getID() || culture.getPopulationPeople() < SplitMinPeople) return false;
        Subspecies main = MainSubspecies(kingdom);
        if (main == null || !main.has_advanced_memory) return false;
        City city = PickCity(kingdom, candidate => candidate.culture == culture && Estranged(candidate, kingdom, main) &&
                                                   !CultureService.IsCityMainCultureLocked(candidate));
        if (city == null || RecentlySplit(culture)) return false;
        Actor founder = Founder(kingdom, city, null, out bool spawned);
        if (founder == null) return false;
        Culture split = World.world.cultures.newCulture(founder, pAddDefaultTraits: false);
        if (split?.data == null)
        {
            Discard(founder, spawned);
            return false;
        }
        // 名字：clone 之后取"某国-某城派生文化"，不再改成模组文化的显示名(见 CulturePatch.SyncCultureDisplayName)
        split.cloneAndEvolveOnomastics(culture);
        // 照母文化抄特质(按编号抄：同原版，与已有特质相抵的不抄)
        foreach (string trait in culture.getTraitsAsStrings()) split.addTrait(trait);
        // 君主恰在这座城时不跟着改(国家文化不随这城分化)
        if (!KingdomRulers.IsRulerOf(PersonView.Of(founder), kingdom))
        {
            founder.setCulture(split);
            split.forceConvertSameSpeciesAroundUnit(founder);
        }
        city.culture = split;
        World.world.cultures.setDirtyCities();
        Settle(founder);
        _splits++;
        TranslateHelper.LogEventMessage(string.Format(LM.Get("identity_culture_divide"), kingdom.GetKingdomName(), city.GetCityName(),
            culture.name, split.name), kingdom);
        return true;
    }

    private static bool RecentlySplit(Culture culture)
    {
        foreach (Culture other in World.world.cultures)
            if (other?.data != null && other != culture && other.data.parent_culture_id == culture.data.id &&
                other.getAge() < SplitCooldownYears) return true;
        return false;
    }

    private static bool TrySplitReligion(Kingdom kingdom)
    {
        if (Random.value >= SplitChance || !kingdom.hasReligion() || kingdom.cities.Count < 2) return false;
        Religion religion = kingdom.religion;
        FaithType faith = ReligionFaith.Of(religion);
        if (faith is FaithType.Church or FaithType.Islam || PapacySystem.Papacy(religion) != null) return false;
        if (kingdom.hasCulture() && kingdom.culture.hasTrait("legacy_keepers")) return false;
        if (religion.getAge() < SplitMinYears || religion.data.creator_kingdom_id == kingdom.getID() ||
            religion.countUnits() < SplitMinPeople) return false;
        Subspecies main = MainSubspecies(kingdom);
        if (main == null || !main.has_advanced_memory) return false;
        City holy = religion.GetCity();
        City city = PickCity(kingdom, candidate => candidate.religion == religion && candidate != holy &&
                                                   Estranged(candidate, kingdom, main));
        if (city == null || RecentlySplit(religion)) return false;
        Actor founder = Founder(kingdom, city, null, out bool spawned);
        if (founder == null) return false;
        Religion split = World.world.religions.newReligion(founder, pAddDefaultTraits: false);
        if (split?.data == null)
        {
            Discard(founder, spawned);
            return false;
        }
        // 照母宗教抄特质(按编号抄：同原版，与已有特质相抵的不抄)
        foreach (string trait in religion.getTraitsAsStrings()) split.addTrait(trait);
        split.data.name = string.Format(LM.Get("national_branch_name"), city.GetCityName(), religion.name);
        ReligionExtension.ReligionExtraData data = split.GetOrCreate();
        data.ParentReligionId = religion.data.id;
        data.SplitAt = World.world.getCurWorldTime();
        data.Faith = faith.ToString();
        data.Sphere = ReligionSphere.SphereOf(religion);
        split.SetCity(city);
        if (!KingdomRulers.IsRulerOf(PersonView.Of(founder), kingdom))
        {
            founder.setReligion(split);
            split.forceConvertSameSpeciesAroundUnit(founder);
        }
        BackgroundReligionSystem.Convert(city, split, religion);
        Settle(founder);
        string text = string.Format(LM.Get("identity_religion_schism"), kingdom.GetKingdomName(), city.GetCityName(), religion.name, split.name);
        // 创教时(ReligionPatch)记下的"某某创立"用的是改名前的名字，清掉，由分立那条起头
        ReligionChronicle.Clear(split);
        ReligionChronicle.Record(religion, split, ReligionChronicle.KindSchism, text);
        _schisms++;
        TranslateHelper.LogEventMessage(text, kingdom);
        return true;
    }

    private static bool RecentlySplit(Religion religion)
    {
        double now = World.world.getCurWorldTime();
        foreach (Religion other in World.world.religions)
        {
            if (other?.data == null || other == religion) continue;
            ReligionExtension.ReligionExtraData data = other.GetOrCreate();
            if (data.ParentReligionId == religion.data.id && data.SplitAt >= 0d && data.SplitAt <= now &&
                Date.getYearsSince(data.SplitAt) < SplitCooldownYears) return true;
        }
        return false;
    }

    #endregion

    #region 写书

    private static void TryBook(Kingdom kingdom)
    {
        if (Random.value >= BookChance) return;
        Actor author = BookAuthor(kingdom, out bool spawned);
        if (author == null) return;
        Book book = World.world.books.generateNewBook(author);
        if (book == null)
        {
            Discard(author, spawned);
            return;
        }
        _books++;
        TranslateHelper.LogEventOnly(string.Format(LM.Get("identity_new_book"), kingdom.GetKingdomName(), author.getName(), book.name), kingdom);
        Settle(author);
    }

    // 执笔人：君主所在的城能藏书就是君主，否则挑一座能藏书的城(都城优先)找创立者(城主、城里的实体，无小人时请一位读书人)；
    // 执笔人要有文化与语言(同原版写书谋划)。【第 5 步要处理】君主改纯数据后第一条拿不到实体，见 Founder
    private static Actor BookAuthor(Kingdom kingdom, out bool spawned)
    {
        spawned = false;
        // (纯数据君主没有实体：走下面的 Founder，那里会按城落成君主)
        Actor king = kingdom.RulerBody();
        if (king?.data != null && !king.isRekt() && king.isAlive() && king.city != null && king.city.hasBookSlots() &&
            king.hasCulture() && king.hasLanguage()) return king;
        City city = kingdom.capital != null && kingdom.capital.hasBookSlots() ? kingdom.capital
            : PickCity(kingdom, candidate => candidate.hasBookSlots());
        // 请来的读书人文化、语言随本城：本城没有就不请
        return city == null ? null : Founder(kingdom, city, actor => actor.hasCulture() && actor.hasLanguage(), out spawned,
            mayCall: city.hasCulture() && city.hasLanguage());
    }

    #endregion

    #region 宗教仪式

    private static void TryRite(Kingdom kingdom)
    {
        // 独立核心没有地图(天灾、云、召唤、地貌都落在地图上)，不办
        if (MapBox.instance == null) return;
        if (WorldLawLibrary.world_law_rites?.isEnabled() != true || !kingdom.hasReligion()) return;
        Religion religion = kingdom.religion;
        if (religion.possible_rites == null || religion.possible_rites.Count == 0 || Random.value >= RiteChance) return;
        // 按原版的权重(pot_rate)挑一项眼下办得成的
        var pool = new List<(PlotAsset rite, City target)>();
        int total = 0;
        foreach (PlotAsset rite in religion.possible_rites.Distinct())
        {
            if (rite == null || !RiteSet.Contains(rite.id)) continue;
            City target = Target(kingdom, rite.id);
            if (target == null) continue;
            pool.Add((rite, target));
            total += Mathf.Max(1, rite.pot_rate);
        }
        if (total == 0) return;
        int roll = Random.Range(0, total);
        foreach ((PlotAsset rite, City target) in pool)
        {
            roll -= Mathf.Max(1, rite.pot_rate);
            if (roll >= 0) continue;
            City place = target;
            if (Perform(kingdom, rite.id, ref place)) Finish(kingdom, religion, rite, place);
            return;
        }
    }

    // 仪式所指的城：咖啡在本国都城，护盾为全国(地貌变形落在都城)，其余都是随机一个敌国的随机一城(有地块的)；
    // 煽动叛乱挑敌国里眼下起得了事的非都城(见 ReligiousTension.CanRevolt)
    private static City Target(Kingdom kingdom, string id)
    {
        City capital = kingdom.capital?.data != null && !kingdom.capital.isRekt() ? kingdom.capital : null;
        switch (id)
        {
            case "big_cast_coffee":
            case "big_cast_bubble_shield":
                return capital;
        }
        if (Summons.Contains(id) && PureMapMode.Enabled) return null;
        if (id == "summon_living_plants" && (AssetManager.actor_library.get("living_plants")?.units?.Count ?? 0) > 100) return null;
        using ListPool<Kingdom> enemies = kingdom.getEnemiesKingdoms();
        if (enemies.Count == 0) return null;
        if (id == "cause_rebellion")
        {
            if (!WorldLawLibrary.world_law_rebellions.isEnabled() || SecessionGate.Forbids()) return null;
            var cities = new List<City>();
            foreach (Kingdom enemy in enemies)
                if (enemy?.data != null && !enemy.isRekt())
                    foreach (City city in enemy.cities)
                        if (city?.data != null && !city.isRekt() && !city.isCapitalCity() && city.hasZones() &&
                            !Compatibility.AncientWarfareCompatibility.OwnsObject(city) && ReligiousTension.CanRevolt(city))
                            cities.Add(city);
            return cities.Count == 0 ? null : cities[Random.Range(0, cities.Count)];
        }
        List<Kingdom> armed = enemies.Where(enemy => enemy?.data != null && !enemy.isRekt() && enemy.hasCities()).ToList();
        if (armed.Count == 0) return null;
        Kingdom target = armed[Random.Range(0, armed.Count)];
        List<City> zoned = target.cities.Where(city => city?.data != null && !city.isRekt() && city.hasZones()).ToList();
        return zoned.Count == 0 ? null : zoned[Random.Range(0, zoned.Count)];
    }

    private static WorldTile RandomTile(City city) => city.zones.GetRandom()?.getRandomTile();

    // 效果照原版各仪式(PlotsLibrary.addMagicRites)；原版效果函数要施法者的地方(陨石、雷击记功)不记施法者。
    // target 交回实际落点(魔鬼反噬落到本国都城)
    private static bool Perform(Kingdom kingdom, string id, ref City target)
    {
        if (!target.hasZones()) return false;
        switch (id)
        {
            case "summon_meteor_rain":
                for (int i = Random.Range(3, 8); i > 0; i--)
                {
                    WorldTile tile = RandomTile(target);
                    if (tile != null) Meteorite.spawnMeteoriteDisaster(tile);
                }
                return true;
            case "summon_earthquake":
            {
                WorldTile tile = RandomTile(target);
                if (tile == null) return false;
                Earthquake.startQuake(tile, EarthquakeType.SmallDisaster);
                return true;
            }
            case "summon_thunderstorm":
            {
                WorldTile tile = RandomTile(target);
                if (tile == null) return false;
                MapBox.spawnLightningMedium(tile, 0.15f);
                int strikes = Random.Range(5, 13);
                for (int i = 0; i < strikes; i++)
                {
                    WorldTile strike = Toolbox.getRandomTileWithinDistance(tile, 10);
                    if (strike == null) continue;
                    DelayedActionsManager.addAction(() => MapBox.spawnLightningMedium(strike, 0.15f), Random.Range(0.1f, 0.75f) * i);
                }
                return true;
            }
            case "summon_stormfront":
                return Clouds(target, "cloud_lightning", 5, 15);
            case "summon_hellstorm":
                return Clouds(target, "cloud_fire", 3, 5);
            case "summon_demons":
                // 原版：魔鬼有时反噬，落到施法者自己的城里
                if (Random.value < 0.0666f && kingdom.capital?.data != null && kingdom.capital.hasZones()) target = kingdom.capital;
                return Summon(kingdom, target, "demon", 5, 10, joinCasters: false);
            case "summon_angles":
                return Summon(kingdom, target, "angle", 3, 7, joinCasters: true);
            case "summon_skeletons":
                // 骷髅法则关着不召(2026-12-08 用户：世界法则不生效)
                if (!EmpireCraft.Scripts.GameLibrary.EmpireCraftWorldLawLibrary.empirecraft_law_allow_skeleton.isEnabled()) return false;
                return Summon(kingdom, target, "skeleton", 6, 13, joinCasters: true);
            case "summon_living_plants":
                foreach (WorldTile field in target.calculated_farm_fields)
                    if (field.hasBuilding()) ActionLibrary.tryToMakeFloraAlive(field.building, pFullyGrownOnly: false);
                return true;
            case "big_cast_coffee":
                foreach (Actor unit in target.getUnits().ToList())
                    if (unit?.data != null && unit.isAlive()) unit.addStatusEffect("caffeinated");
                return true;
            case "big_cast_bubble_shield":
                foreach (Actor unit in kingdom.getUnits().ToList())
                    if (unit?.data != null && unit.isAlive() && unit.isProfession(UnitProfession.Warrior)) unit.addStatusEffect("shield");
                return true;
            case "big_cast_madness":
                foreach (Actor unit in target.getUnits().ToList())
                    if (unit?.data != null && unit.isAlive() && Random.value < 0.05f) unit.addTrait("madness");
                return true;
            case "big_cast_slowness":
                foreach (Actor unit in target.getUnits().ToList())
                    if (unit?.data != null && unit.isAlive() && unit.isProfession(UnitProfession.Warrior)) unit.addStatusEffect("slowness");
                return true;
            case "cause_rebellion":
                return Incite(kingdom, target);
        }
        return false;
    }

    // 原版：一列云从城的西缘由南往北排开，随风飘过全城
    private static bool Clouds(City city, string cloud, int min, int max)
    {
        int left = MapBox.width, bottom = MapBox.height, top = 0;
        foreach (TileZone zone in city.zones)
        {
            WorldTile center = zone?.centerTile;
            if (center == null) continue;
            left = Mathf.Min(left, center.x);
            bottom = Mathf.Min(bottom, center.y);
            top = Mathf.Max(top, center.y);
        }
        if (top < bottom) return false;
        int count = Random.Range(min, max + 1);
        int step = (top - bottom) / count;
        for (int i = 0; i < count; i++)
        {
            int x = Mathf.Clamp(left + Random.Range(-7, 8), 0, MapBox.width - 1);
            WorldTile tile = MapBox.instance.GetTileSimple(x, bottom + step * i);
            if (tile == null) continue;
            (EffectsLibrary.spawn("fx_cloud", tile, cloud) as Cloud)?.setLifespan(Random.Range(20f, 60f));
        }
        return true;
    }

    private static bool Summon(Kingdom kingdom, City city, string assetId, int min, int max, bool joinCasters)
    {
        int count = Random.Range(min, max + 1);
        int spawned = 0;
        for (int i = 0; i < count; i++)
        {
            WorldTile tile = RandomTile(city);
            if (tile == null) continue;
            Actor unit = World.world.units.createNewUnit(assetId, tile, false, 0f, null, null, true, true, false, joinCasters);
            EffectsLibrary.spawn("fx_spawn", tile);
            if (unit == null) continue;
            spawned++;
            if (!joinCasters || !kingdom.isCiv()) continue;
            if (unit.subspecies != null && unit.subspecies.isJustCreated()) unit.subspecies.addTrait("prefrontal_cortex");
            unit.joinKingdom(kingdom);
        }
        return spawned > 0;
    }

    // 煽动叛乱：照模组的举教起事(本城分出来立国、新国奉本城之教，见 ReligiousTension.StartRevolt)
    private static bool Incite(Kingdom kingdom, City city)
    {
        if (!ReligiousTension.CanRevolt(city)) return false;
        string cityName = city.GetCityName();
        string history = string.Format(LM.Get("rite_revolt_history"), cityName, kingdom.GetKingdomName(), RiteName("cause_rebellion"));
        return ReligiousTension.StartRevolt(city, "rebellion_reason_rite", history,
            string.Format(LM.Get("rite_revolt_kingdom_name"), cityName),
            string.Format(LM.Get("rite_revolt_war_name"), cityName), history);
    }

    private static string RiteName(string id) => ("plot_" + id).Localize();

    private static void Finish(Kingdom kingdom, Religion religion, PlotAsset rite, City target)
    {
        Transform(religion);
        _rites++;
        bool self = rite.id is "big_cast_coffee" or "big_cast_bubble_shield";
        string text = self
            ? string.Format(LM.Get("identity_rite_self"), kingdom.GetKingdomName(), religion.name, RiteName(rite.id))
            : string.Format(LM.Get("identity_rite"), kingdom.GetKingdomName(), religion.name, RiteName(rite.id), target.GetCityName());
        TranslateHelper.LogEventMessage(text, kingdom);
    }

    // 仪式之后的地貌变形(原版 afterRiteWorldTransform)：盖亚之约没开时，按国教的一条变形教义在全图随机一块陆地上改出一片地貌
    private static void Transform(Religion religion)
    {
        if (WorldLawLibrary.world_law_gaias_covenant.isEnabled() || religion?.data == null) return;
        List<ReligionTrait> transforms = religion.getTraits().Where(trait => trait != null && trait.group_id == "transformation" &&
                                                                             !string.IsNullOrEmpty(trait.transformation_biome_id)).ToList();
        if (transforms.Count == 0) return;
        ReligionTrait chosen = transforms[Random.Range(0, transforms.Count)];
        TileTypeBase high = AssetManager.biome_library.get(chosen.transformation_biome_id)?.getTileHigh();
        TileIsland island = World.world.islands_calculator?.getRandomIslandGround();
        WorldTile center = island?.regions != null && island.regions.Count > 0 ? island.getRandomTile() : null;
        if (high == null || center == null) return;
        WorldBehaviourActionBiomes.trySpreadBiomeAround(center, high);
        BrushData brush = Brush.get(2, "special_");
        if (brush?.pos == null || brush.pos.Length == 0) return;
        List<BrushPixelData> pixels = brush.pos.ToList();
        int count = Random.Range((int)(pixels.Count * 0.25f), (int)(pixels.Count * 0.5f));
        for (int i = 0; i < count && pixels.Count > 0; i++)
        {
            int index = Random.Range(0, pixels.Count);
            BrushPixelData pixel = pixels[index];
            pixels.RemoveAt(index);
            WorldTile tile = MapBox.instance.GetTile(center.x + pixel.x, center.y + pixel.y);
            if (tile != null) WorldBehaviourActionBiomes.trySpreadBiomeAround(tile, high, pCheckRoad: false, pCheckBonuses: false, pForce: true);
        }
    }

    #endregion
}
