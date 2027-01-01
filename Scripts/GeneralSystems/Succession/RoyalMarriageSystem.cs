using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 王室联姻与继承(西方封建制、阿拉伯政体的君主国；用户 2026-10-19 选"西方与阿拉伯君主国"，华夏、游牧走和亲，
// 见 FrontierRelations。原始封建制 2026-11-06 改为君主制后也议婚：印度从阿拉伯政体改走它，孔雀、莫卧儿与班图诸王国照旧联姻)：
//   ① 联姻：每年各国可能为储君、国王(没有正室时)、成年未婚的王子公主向他国王室议婚——对方的国王、储君或王子公主，
//      异性、成年、未婚、不是近亲；看对方国力、是否接壤、信仰与文化是否相同、两国好感，配国王、储君的更体面。
//      只与够得着的国家议婚(用户 2026-11-04 "超远距离外交的bug"；以前全世界的王室都挑，隔半个地图也结亲)：
//      通达层算好后(用户 2026-11-06 同意，见 ConnectivitySystem)按本国派使节过去的人员往来强度(本国的航海档、路，不要战舰)
//      不低于 diplomacy_min_strength(0.25)；近便加分 marriage_bonus(1.5) × 强度(以前接壤或隔海相望一律 +1.5)。
//      再收紧到邻近(用户 2026-12-17 "收紧到邻近国家"；群友"婚姻能结这么远")：接壤、隔一国，或隔着窄海相望；帝国与大国可以再远一步(见 Nearby)。
//      没算好时照旧同宣战的远近(WarReach.Reachable：接壤、同一块陆地上相距不远且不隔着过不去的无人区，或隔海在水师辐射内)。
//      一方是在位君主或储君的，另一方嫁(入赘)过去；两位在位君主联姻则各守其国，子女日后兼承两国；都不是的，
//      女方嫁到男方的国家。两国结为姻亲(西方只有一方是君主、储君的才算，见 Binds)：二十年内互不开战，一方遭外敌攻打另一方可能出兵相助。
//   ② 宣称：在位君主与他国君主是隔四代以内的血亲(含外嫁女子的后代)，就对那国王位有继承宣称，可以为此开战
//      (见 FeudalVassalService.CanDeclareExternalWar)。
//   ③ 继承(见 EmpireCraftKingdomBehCheckHeir)：封建王国(阿拉伯按父系，不走这一条)本宗绝嗣，按血缘远近找外嫁宗亲的后代入继；
//      入继者本是别国君主的，两国共主(见 PersonalUnionService)。
public static class RoyalMarriageSystem
{
    private const int PactYears = 20, ClaimDistance = 4, MinAge = 16, MaxAge = 40, KingMaxAge = 60;
    private const float ProposalChance = 0.35f, AidChance = 0.5f;

    public static bool Applies(Kingdom kingdom) =>
        kingdom?.data != null && !kingdom.isRekt() && kingdom.HasRulerPerson() &&
        kingdom.GetRegime()?.type is RegimeType.Feudalism or RegimeType.Arabic or RegimeType.OriginFeudalism;

    #region 议婚(RoyalHouseSystem 每月调用；各国按编号分到十二个月里，每国每年一次机会，不在同一帧里全算)

    private static int _month;

    // 当月轮到的国分帧议婚，一段做到 1 毫秒就停(没抽中、不议婚的一段可以过好几国)：一国议婚要把各国王室挨个比一遍，
    // 以前当月轮到的一帧全议完，明清后期一回几十毫秒(最多八十多)；后来逐国分帧，一国还是一段议完，明清一段仍有二三十毫秒，
    // 一国也分段议了(见 Round、TryArrange)。独立核心照旧当场议完(见 YearlySlices)
    private static readonly YearlySlices Arrangements = new("联姻·议婚");

    public static void Monthly()
    {
        if (World.world?.kingdoms == null) return;
        // 世界法则「禁止AI和亲」(见 DiplomacyLaws)
        if (DiplomacyLaws.MarriageBlocked) return;
        int slot = _month++ % 12;
        Round round = null;
        Arrangements.Start(() => round = new Round(World.world.kingdoms.list.Where(kingdom => kingdom?.data != null && (int)(kingdom.id % 12) == slot).ToList()),
            () => round.Step());
    }

    // 能议婚、抽中了的起一回议婚(分段议，见 Round)；不议的为空
    private static IEnumerator<bool> Propose(Kingdom kingdom)
    {
        // 议到一半立了「禁止AI和亲」的，剩下的不再议
        if (DiplomacyLaws.MarriageBlocked || !Applies(kingdom) || UnityEngine.Random.value >= ProposalChance) return null;
        return (WesternRealm.Applies(kingdom) ? ArrangeSeveral(kingdom) : TryArrange(kingdom)).GetEnumerator();
    }

    // 西方王室子女多往外嫁娶(用户 2026-12-27)：以前一国一年只替排在最前的一位议，别国少有够格的血亲，绝嗣了也没有外家来继
    private static IEnumerable<bool> ArrangeSeveral(Kingdom kingdom)
    {
        var asked = new HashSet<long>();
        for (int i = 1; i <= WesternRules.Config.royal_matches && !DiplomacyLaws.MarriageBlocked && Applies(kingdom); i++)
        {
            foreach (bool step in TryArrange(kingdom, asked)) yield return step;
            // 没有别的人可议了
            if (asked.Count < i) yield break;
        }
    }

    // 这门亲算不算两国结为姻亲(二十年不开战、可能出兵相助)：西方两国之间，只有一方是在位君主、储君的才算；
    // 旁的王子公主嫁娶只留下血缘，不然婚事一多，邻国之间个个打不起仗
    private static bool Binds(Kingdom home, Kingdom other, bool ruling) =>
        ruling || !WesternRealm.Applies(home) || !WesternRealm.Applies(other);

    // 当月轮到的这几国：逐国议婚(先后、抽签同以前)，一国也分段议，做满一段的时限就留到下一帧
    private sealed class Round
    {
        private readonly List<Kingdom> _queue;
        private int _at;
        private Kingdom _kingdom;
        private IEnumerator<bool> _arranging;

        public Round(List<Kingdom> queue) => _queue = queue;

        // 往下议一段：做满一段的时限还有剩下的返回 true
        public bool Step()
        {
            while (true)
            {
                if (_arranging == null)
                {
                    if (_at >= _queue.Count) return false;
                    _kingdom = _queue[_at++];
                    _arranging = Propose(_kingdom);
                    if (_arranging == null)
                    {
                        if (YearlySlices.StepDue()) return _at < _queue.Count;
                        continue;
                    }
                }
                bool more;
                using (FrameProfiler.Measure("联姻·议婚"))
                    try
                    {
                        while ((more = _arranging.MoveNext()) && !YearlySlices.StepDue())
                        {
                        }
                    }
                    catch (Exception exception)
                    {
                        more = false;
                        LogService.LogWarning($"[EmpireCraft][联姻] {_kingdom.data?.name} 议婚失败: {exception.Message}");
                    }
                if (more) return true;
                _arranging.Dispose();
                _arranging = null;
                if (YearlySlices.StepDue()) return _at < _queue.Count;
            }
        }
    }

    // 本国的王室：储君、国王、国王的子女(有实体的；没有实体的储君见 VirtualRoyals)
    private static IEnumerable<Actor> Royals(Kingdom kingdom)
    {
        // (没有实体的君主不在这里：议婚要实体，见 VirtualRoyals)
        Actor king = kingdom.RulerBody();
        Actor heir = kingdom.GetHeir();
        if (heir != null) yield return heir;
        yield return king;
        foreach (Actor child in king?.getChildren(false) ?? Enumerable.Empty<Actor>()) yield return child;
    }

    private static bool Marriageable(Actor actor, Kingdom kingdom)
    {
        if (actor?.data == null || actor.isRekt() || !actor.isAlive() || !actor.isAdult() || actor.IsEmperorPerson()) return false;
        int age = actor.getAge();
        if (age < MinAge || age > (KingdomRulers.IsRulerOf(PersonView.Of(actor), kingdom) ? KingMaxAge : MaxAge)) return false;
        PersonalClanIdentity identity = actor.GetPersonalIdentity();
        return identity != null && !identity.is_concubine && identity.IsFreeToMarry(-2L);
    }

    private static bool Ruling(Actor actor, Kingdom kingdom) =>
        KingdomRulers.IsRulerOf(PersonView.Of(actor), kingdom) || kingdom.HasHeir() && kingdom.GetHeir() == actor;

    // 国王在族谱里的虚拟子女(纯净地图下王子公主多不在地图上；以前只配得到国王、储君，王子公主从不外嫁)，
    // 连同没有实体的储君(立储不落成，排在前头)、没有实体的君主本人(纯净地图，2026-12-03 第 7 期收尾；以前君主本人要实体才议得了婚)：
    // 议婚时按族谱比。纯净地图下定下来也不落成，按族谱成婚(见 Wed)；别的模式定下来才落成
    private static IEnumerable<PersonalClanIdentity> VirtualRoyals(Kingdom kingdom)
    {
        if (!kingdom.HasRulerPerson()) yield break;
        PersonView heir = kingdom.GetHeirPerson();
        PersonalClanIdentity heirPerson = heir.Virtual ? heir.Identity : null;
        if (heirPerson != null) yield return heirPerson;
        PersonView ruler = kingdom.RulerPerson();
        PersonalClanIdentity rulerPerson = PureMapMode.Enabled && ruler.Virtual ? ruler.Identity : null;
        if (rulerPerson != null && rulerPerson.id != heirPerson?.id) yield return rulerPerson;
        foreach (PersonalClanIdentity child in RulerPersonText.Children(ruler).Where(KinRoster.Virtual))
            if (child.id != heirPerson?.id && child.id != rulerPerson?.id) yield return child;
    }

    // 按国判(没有实体的人)：在位君主年纪放宽到 KingMaxAge(同实体)，皇帝不外议婚(同实体)
    private static bool Marriageable(PersonalClanIdentity person, Kingdom kingdom)
    {
        if (!KinRoster.Virtual(person) || person.age < MinAge || person.is_concubine || !person.IsFreeToMarry(-2L)) return false;
        PersonView view = PersonView.Of(person);
        bool ruling = kingdom != null && KingdomRulers.IsRulerOf(view, kingdom);
        if (ruling && kingdom.GetEmpire() is Empire empire && empire.CoreKingdom == kingdom) return false;
        return person.age <= (ruling ? KingMaxAge : MaxAge);
    }

    // 人物版：有实体的照实体判，没有的照族谱判
    private static bool Marriageable(PersonView person, Kingdom kingdom) =>
        person.Body != null ? Marriageable(person.Body, kingdom) : person.Identity != null && Marriageable(person.Identity, kingdom);

    private static bool Ruling(PersonView person, Kingdom kingdom) =>
        KingdomRulers.IsRulerOf(person, kingdom) || person.Identity != null && kingdom.IsHeir(person.Identity);

    private static PersonalClanIdentity IdentityOf(PersonView person) => person.Identity ?? person.Body?.GetPersonalIdentity();

    // 女王、女储君：西方王室议婚更看重她们(子女日后兼承两国，见 WesternRealm)
    // 其次是没有在世兄弟的公主：储君一有意外就轮到她(用户 2026-12-27)
    private static float HeiressBonus(Kingdom kingdom, float rank, PersonalClanIdentity person, bool female) =>
        !female || !WesternRealm.Applies(kingdom) ? 0f : WesternRules.Config.Heiress(true, rank > 0f, rank <= 0f && Brotherless(person));

    private static bool Brotherless(PersonalClanIdentity person)
    {
        if (person == null) return false;
        PersonalClanIdentity parent = SpecificClanManager.getPerson(person.father) ?? SpecificClanManager.getPerson(person.mother);
        return parent != null && !(parent.children ?? new List<long>()).Select(SpecificClanManager.getPerson)
            .Any(child => child is { is_alive: true, disinherited: false } && child.sex == ActorSex.Male);
    }

    private static bool Marriageable(PersonalClanIdentity person) =>
        KinRoster.Virtual(person) && person.age >= MinAge && person.age <= MaxAge && !person.is_concubine &&
        person.IsFreeToMarry(-2L);

    // 议一国的婚：挨国比各国王室，比一国停一停(分段议，见 Round)；比完定下来之前再看一遍两边还合不合格(见 StillOn)
    private static IEnumerable<bool> TryArrange(Kingdom kingdom, HashSet<long> asked = null)
    {
        // 储君在先(同 Royals)：没有实体的储君(立储不落成)按族谱比，定下来才落成
        PersonView ownHeir = kingdom.GetHeirPerson();
        // asked：这一年已经替他议过的(见 ArrangeSeveral)
        bool Fresh(PersonalClanIdentity person) => asked == null || person == null || !asked.Contains(person.id);
        PersonalClanIdentity heirPerson = ownHeir.Virtual && Marriageable(ownHeir.Identity) && Fresh(ownHeir.Identity) ? ownHeir.Identity : null;
        Actor royal = heirPerson != null ? null : Royals(kingdom).Distinct().FirstOrDefault(actor => Marriageable(actor, kingdom) && Fresh(actor.GetPersonalIdentity()));
        PersonalClanIdentity royalPerson = heirPerson ??
                                           (royal != null ? royal.GetPersonalIdentity() : VirtualRoyals(kingdom).FirstOrDefault(person => Marriageable(person, kingdom) && Fresh(person)));
        if (royalPerson == null) yield break;
        asked?.Add(royalPerson.id);
        ActorSex royalSex = royal != null ? royal.data.sex : royalPerson.sex;
        (Actor partner, PersonalClanIdentity person, Kingdom other) best = (null, null, null);
        float bestScore = float.MinValue;
        // 本方的祖先表算一份，同各国候选逐个比近亲时共用(以前每比一个候选重算一遍六代祖先)；判法同 KinshipRules.AreCloseKin
        Dictionary<long, int> royalAncestors = KinshipRules.AncestorsOf(royalPerson);
        bool CloseKin(Actor candidate)
        {
            if (royal != null)
            {
                if (candidate == null) return false;
                if (royal == candidate || royal.isParentOf(candidate) || candidate.isParentOf(royal)) return true;
            }
            return KinshipRules.AreCloseKin(royalPerson, royalAncestors, candidate.GetPersonalIdentity());
        }
        // 本国的文化(逐个候选算分时不再每回重取)
        string ownCulture = null;
        bool ownCultureKnown = false;
        // 开议时点好各国(分段议，中间亡了的下面照旧跳过)
        foreach (Kingdom other in World.world.kingdoms.list.ToList())
        {
            yield return true;
            if (other == kingdom || other?.data == null || other.isRekt() || !other.HasRulerPerson() ||
                !RegimeManager.IsMonarchy(other.GetRegime()?.type) || kingdom.isInWarWith(other)) continue;
            // 两国好感(原版 getOpinion 每取一回都把两边的好感从头重算一遍)：挑到第一个合格的候选时才取，好感太差(< -30)的国照旧整国跳过。
            // 以前每回议婚先把一百多国的好感都重算一遍，多数国家根本没有合格的候选；取不取好感不影响候选的判定，结果同以前
            float opinion = 0f;
            bool Liked()
            {
                opinion = World.world.diplomacy?.getOpinion(kingdom, other)?.total ?? 0;
                return opinion >= -30f;
            }
            bool? reach = null;
            float contact = -1f;
            // 同一国的几样(国力、近便、同教、同文化)对各候选都一样：头一回算分时取一次(以前每个候选各取一遍；
            // 没有合适候选的国也先算国力)。加法次序、随机数(逐个候选各掷一次)照旧
            bool known = false, near = false, sameFaith = false, sameCulture = false;
            float realm = 0f, caste = 0f;
            float Score(float rank)
            {
                if (!known)
                {
                    known = true;
                    realm = (float)Math.Log10(1d + other.GetNationalPower());
                    near = contact < 0f && StraitReach.Near(kingdom, other);
                    sameFaith = kingdom.religion != null && kingdom.religion == other.religion;
                    if (!ownCultureKnown)
                    {
                        ownCultureKnown = true;
                        ownCulture = CultureService.GetRealmCulture(kingdom);
                    }
                    sameCulture = ownCulture == CultureService.GetRealmCulture(other);
                    caste = CasteSystem.MarriageScore(kingdom, other);
                }
                float score = realm + opinion / 50f + UnityEngine.Random.Range(0f, 1.5f) + rank;
                if (contact >= 0f) score += ConnectivitySystem.Config.marriage_bonus * contact;
                else if (near) score += 1.5f;
                if (sameFaith) score += 1f;
                if (sameCulture) score += 0.5f;
                // 种姓文明先问门第：同等的好说，跨等的难(见 CasteSystem)
                score += caste;
                return score;
            }
            foreach (Actor candidate in Royals(other).Distinct())
            {
                if (!Marriageable(candidate, other) || candidate.data.sex == royalSex || CloseKin(candidate)) continue;
                // 好感太差、够不着的国家不议婚(见类头)；量远近不便宜，到这里才量、一国只量一次
                if (reach == null) reach = Liked() && Reach(kingdom, other, out contact);
                if (reach == false) break;
                float rank = KingdomRulers.IsRulerOf(PersonView.Of(candidate), other) ? 3f : other.HasHeir() && other.GetHeir() == candidate ? 2f : 0f;
                float score = Score(rank + HeiressBonus(kingdom, rank, candidate.GetPersonalIdentity(), candidate.data.sex == ActorSex.Female));
                if (score <= bestScore) continue;
                bestScore = score;
                best = (candidate, null, other);
            }
            if (reach == false) continue;
            foreach (PersonalClanIdentity candidate in VirtualRoyals(other))
            {
                if (!Marriageable(candidate, other) || candidate.sex == royalSex || KinshipRules.AreCloseKin(royalPerson, royalAncestors, candidate)) continue;
                if (reach == null) reach = Liked() && Reach(kingdom, other, out contact);
                if (reach == false) break;
                // 配君主、储君的更体面(没有实体的按族谱身份认)
                float rank = KingdomRulers.IsRulerOf(PersonView.Of(candidate), other) ? 3f : other.IsHeir(candidate) ? 2f : 0f;
                float score = Score(rank + HeiressBonus(kingdom, rank, candidate, candidate.sex == ActorSex.Female));
                if (score <= bestScore) continue;
                bestScore = score;
                best = (null, candidate, other);
            }
        }
        if (best.other == null) yield break;
        // 分段比到这里可能隔了几帧：这期间立了「禁止AI和亲」、亡了国、两国开战，或两边谁婚配了、过世了的，这门亲作罢
        if (!StillOn(kingdom, royal, royalPerson, heirPerson != null, best.other, best.partner, best.person)) yield break;
        using var wedding = FrameProfiler.Measure("联姻·成婚");
        // 纯净地图：按族谱成婚，谁都不落成(两边都有实体的照实体结亲，见 Wed)
        if (PureMapMode.Enabled)
        {
            Wed(kingdom, royal != null ? PersonView.Of(royal) : PersonView.Of(royalPerson), best.other,
                best.partner != null ? PersonView.Of(best.partner) : PersonView.Of(best.person));
            yield break;
        }
        // 定下来了才落成：虚拟的一方落成后照样要成年、可婚，不合格的并回人口。
        // 一方落成了、另一方落成不了，或亲没结成：为这门亲事刚落成的一并并回人口(储君按族谱身份记着，并回后仍是储君)
        bool royalRealized = royal == null, partnerRealized = best.partner == null;
        royal ??= KinRoster.RealizeFirst(new[] { royalPerson }, actor => Marriageable(actor, kingdom), 1);
        Actor partner = royal == null ? null
            : best.partner ?? KinRoster.RealizeFirst(new[] { best.person }, actor => Marriageable(actor, best.other), 1);
        if (royal != null && partner != null)
        {
            Marry(kingdom, royal, best.other, partner);
            if (royal.lover == partner) yield break;
        }
        if (royalRealized) VirtualGenealogySystem.Unrealize(royal);
        if (partnerRealized) VirtualGenealogySystem.Unrealize(partner);
    }

    // 比完定下来之前再看一遍(判法同开议、比各国时)：能议婚、两国都在、对方还是君主国、没开战，两边的人还合格(未婚、成年、在世)
    private static bool StillOn(Kingdom kingdom, Actor royal, PersonalClanIdentity royalPerson, bool virtualHeir, Kingdom other, Actor partner,
        PersonalClanIdentity person) =>
        !DiplomacyLaws.MarriageBlocked && Applies(kingdom) &&
        other?.data != null && !other.isRekt() && other.HasRulerPerson() && RegimeManager.IsMonarchy(other.GetRegime()?.type) && !kingdom.isInWarWith(other) &&
        (royal != null ? Marriageable(royal, kingdom) : virtualHeir ? Marriageable(royalPerson) : Marriageable(royalPerson, kingdom)) &&
        (partner != null ? Marriageable(partner, other) : person != null && Marriageable(person, other));

    // 议婚够得着(见类头)：contact 为本国派使节过去的强度(还没算为 -1)
    private static bool Reach(Kingdom kingdom, Kingdom other, out float contact)
    {
        using var timing = FrameProfiler.Measure("联姻·量远近");
        contact = ConnectivitySystem.ContactStrength(kingdom, other);
        return (contact >= 0f ? contact >= ConnectivitySystem.Config.diplomacy_min_strength : WarReach.Reachable(kingdom, other)) && Nearby(kingdom, other);
    }

    // 邻近的国家按几步走得到记一份，缓存两秒(真实时间)：议婚、外交页都要对各国逐个问
    private const float NearSeconds = 2f;
    private static readonly Dictionary<long, (float at, Dictionary<Kingdom, int> steps)> NearCache = new();

    private static bool Great(Kingdom kingdom) =>
        kingdom.IsEmpire() || (kingdom.cities?.Count ?? 0) >= ConnectivitySystem.Config.marriage_great_cities;

    // 议婚的远近：两家里有一家是大国就按大国的步数
    public static bool Nearby(Kingdom a, Kingdom b)
    {
        if (a?.data == null || b?.data == null || a.isRekt() || b.isRekt()) return false;
        ConnectivityConfig config = ConnectivitySystem.Config;
        bool great = Great(a) || Great(b);
        bool overland = StepsFrom(a).TryGetValue(b, out int steps) && steps <= (great ? config.marriage_steps_great : config.marriage_steps);
        // 接壤的不量
        if (overland && steps == 1 && a.IsNeighbourWith(b)) return true;
        // 大国幅员广，隔着一国也能远在天边：再按两国最近的两座城量一量
        float limit = overland ? great ? config.marriage_land_tiles_great : config.marriage_land_tiles : great ? config.marriage_sea_tiles_great : config.marriage_sea_tiles;
        limit *= limit;
        foreach (City city in a.cities ?? new List<City>())
            foreach (City other in b.cities ?? new List<City>())
                if (city?.data != null && other?.data != null && (city.city_center - other.city_center).sqrMagnitude <= limit) return true;
        return false;
    }

    private static Dictionary<Kingdom, int> StepsFrom(Kingdom kingdom)
    {
        float now = Time.unscaledTime;
        if (NearCache.TryGetValue(kingdom.id, out var cached) && now >= cached.at && now - cached.at < NearSeconds) return cached.steps;
        if (NearCache.Count > 256) NearCache.Clear();
        ConnectivityConfig config = ConnectivitySystem.Config;
        int most = Math.Max(config.marriage_steps, config.marriage_steps_great);
        var steps = new Dictionary<Kingdom, int>();
        var asked = new HashSet<long>();
        var edge = new List<Kingdom> { kingdom };
        for (int step = 1; step <= most && edge.Count > 0; step++)
        {
            var next = new List<Kingdom>();
            foreach (Kingdom from in edge)
            {
                // 同一个帝国的成员问出来是同一圈邻国，只问一回
                Empire empire = from.GetEmpire();
                if (!asked.Add(empire != null && !empire.isRekt() && !empire.IsArchived() ? -empire.id - 1L : from.id)) continue;
                foreach (Kingdom other in WarReach.WalkableNeighbourKingdoms(from))
                    if (other?.data != null && other != kingdom && !steps.ContainsKey(other))
                    {
                        steps[other] = step;
                        next.Add(other);
                    }
            }
            edge = next;
        }
        NearCache[kingdom.id] = (now, steps);
        return steps;
    }

    // 和亲(见 FrontierRelations)：本国君主的女儿或宗室女嫁给对方君主或储君；成了返回出嫁的人，没有合适的人返回 default(Exists 为假)
    // 两家眼下有没有配得上的人：只看不定亲(遣使求亲、手机上的联姻先问一句)。按实体挑的那一路不先看，到时再说
    public static bool HasMatch(Kingdom home, Kingdom other) =>
        home?.data != null && other?.data != null && home.HasRulerPerson() && other.HasRulerPerson() && (!DiplomacyLaws.MarriageBlocked || DiplomacyLaws.Scenario) &&
        (!PureMapMode.Enabled || ArrangeHeqinByPerson(home, other, look: true).Exists);

    public static PersonView ArrangeHeqin(Kingdom home, Kingdom other)
    {
        if (home?.data == null || other?.data == null || !home.HasRulerPerson() || !other.HasRulerPerson()) return default;
        // 世界法则「禁止AI和亲」：满蒙联姻、边疆和亲、买和、朝议和亲都经这里(以前只拦议婚月结)
        if (DiplomacyLaws.MarriageBlocked && !DiplomacyLaws.Scenario) return default;
        if (PureMapMode.Enabled) return ArrangeHeqinByPerson(home, other);
        return PersonView.Of(ArrangeHeqinBodies(home, other));
    }

    // 纯净地图：新郎(对方君主、储君)、新娘(本国君主的女儿、宗室女)都按人挑，按族谱成婚，谁都不落成(2026-12-03 第 7 期收尾；
    // 以前没有实体的君主当不了新郎，新娘、储君定了亲才落成)
    private static PersonView ArrangeHeqinByPerson(Kingdom home, Kingdom other, bool look = false)
    {
        PersonView groom = new[] { other.RulerPerson(), other.GetHeirPerson() }
            .FirstOrDefault(person => person.Alive && person.Male && Marriageable(person, other));
        PersonalClanIdentity groomPerson = groom.Exists ? IdentityOf(groom) : null;
        if (groomPerson == null) return default;
        bool Fit(PersonView person)
        {
            if (!person.Alive || person.Male || Ruling(person, home) || !Marriageable(person, home)) return false;
            PersonalClanIdentity identity = IdentityOf(person);
            return identity != null && identity.id != groomPerson.id && !KinshipRules.AreCloseKin(identity, groomPerson);
        }
        // 先君主的女儿，再宗室女(地图上有实体的在前，同实体那一路)
        SpecificClan royalClan = home.GetEmpire()?.EmpireSpecificClan ?? RulerPersonText.ClanOf(home.RulerPerson());
        IEnumerable<PersonView> bodies = (home.RulerBody()?.getChildren(false) ?? Enumerable.Empty<Actor>())
            .Concat(home.GetEmpire()?.EmpireSpecificClan?.AllAliveMembers ?? Enumerable.Empty<Actor>())
            .Where(actor => actor?.data != null && !actor.isRekt()).Select(PersonView.Of);
        IEnumerable<PersonView> kin = RulerPersonText.Children(home.RulerPerson()).Concat(KinRoster.Lineage(royalClan))
            .Where(person => person != null).Select(PersonView.Of);
        PersonView bride = bodies.Concat(kin).FirstOrDefault(Fit);
        if (!bride.Exists || !look && !Wed(home, bride, other, groom, log: false)) return default;
        return bride;
    }

    private static Actor ArrangeHeqinBodies(Kingdom home, Kingdom other)
    {
        Actor groom = new[] { other.RulerBody(), other.GetHeir() }
            .FirstOrDefault(actor => actor != null && actor.isSexMale() && Marriageable(actor, other));
        // 储君没有实体(立储不落成)：按族谱判能不能娶，和亲定了才落成
        PersonView heir = groom == null ? other.GetHeirPerson() : default;
        PersonalClanIdentity groomPerson = groom != null ? groom.GetPersonalIdentity()
            : heir.Virtual && heir.Identity?.sex == ActorSex.Male && Marriageable(heir.Identity) ? heir.Identity : null;
        if (groom == null && groomPerson == null) return null;
        IEnumerable<Actor> clan = home.GetEmpire()?.EmpireSpecificClan?.AllAliveMembers ?? Enumerable.Empty<Actor>();
        bool Fit(Actor actor) => actor != null && actor.isSexFemale() && !Ruling(actor, home) &&
                                 Marriageable(actor, home) && (groom != null
                                     ? !KinshipRules.AreCloseKin(actor, groom)
                                     : !KinshipRules.AreCloseKin(actor.GetPersonalIdentity(), groomPerson));
        Actor bride = (home.RulerBody()?.getChildren(false) ?? Enumerable.Empty<Actor>()).Concat(clan).Distinct().FirstOrDefault(Fit);
        // 纯净地图下公主、宗室女多是虚拟族人：先君主的女儿，再宗室女，落成一位(以前地图上没有就和不成亲)。
        // 先按族谱排出人选，等新郎有了实体再落成(以前新娘先落成，没有实体的储君落成失败时新娘留在地图上)
        List<PersonalClanIdentity> virtualBrides = null;
        if (bride == null)
        {
            SpecificClan royalClan = home.GetEmpire()?.EmpireSpecificClan ?? RulerPersonText.ClanOf(home.RulerPerson());
            IEnumerable<PersonalClanIdentity> daughters = RulerPersonText.Children(home.RulerPerson());
            virtualBrides = daughters.Concat(KinRoster.Lineage(royalClan))
                .Where(person => person.sex == ActorSex.Female && Marriageable(person) &&
                                 !KinshipRules.AreCloseKin(person, groomPerson))
                .GroupBy(person => person.id).Select(group => group.First()).ToList();
            if (virtualBrides.Count == 0) return null;
        }
        // 和亲定了：没有实体的储君这时落成，落成复核不过的储位另立(见 EmpireCraftKingdomBehCheckHeir.HeirBody)
        bool groomWasVirtual = groom == null;
        groom ??= EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.HeirBody(other);
        if (groom == null || !groom.isSexMale()) return null;
        bool brideWasVirtual = bride == null;
        bride ??= KinRoster.RealizeFirst(virtualBrides, Fit, 2);
        if (bride != null) Marry(home, bride, other, groom, log: false);
        if (bride != null && bride.hasLover()) return bride;
        // 亲没和成：为这门亲事落成的(新娘、没有实体的储君)当场并回人口；储君按族谱身份记着，并回后仍是储君
        if (brideWasVirtual) VirtualGenealogySystem.Unrealize(bride);
        if (groomWasVirtual) VirtualGenealogySystem.Unrealize(groom);
        return null;
    }

    // 按人成婚(纯净地图)：两边都有实体的照实体结亲(Marry)；否则按族谱成婚(VirtualGenealogySystem.Wed：本宗承嗣的一方为主)，
    // 谁去谁的国家同 Marry——没有实体的人改族谱记的城(在任的官先卸任)，有实体的照实体搬。成了返回真
    private static bool Wed(Kingdom home, PersonView royal, Kingdom other, PersonView partner, bool log = true)
    {
        if (royal.Body != null && partner.Body != null)
        {
            Marry(home, royal.Body, other, partner.Body, log);
            return royal.Body.lover == partner.Body;
        }
        PersonalClanIdentity a = IdentityOf(royal), b = IdentityOf(partner);
        if (a == null || b == null || a.id == b.id) return false;
        bool aHeads = a.IsHeirPriority();
        PersonalClanIdentity head = aHeads ? a : b, spouse = aHeads ? b : a;
        // 鳏寡的先清掉已故配偶的记录(同 Marry)
        if (head.hasLover() && head.IsFreeToMarry(-2L)) head.lover = (-1L, -1L);
        if (spouse.hasLover() && spouse.IsFreeToMarry(-2L)) spouse.lover = (-1L, -1L);
        if (!VirtualGenealogySystem.Wed(head, spouse)) return false;
        bool royalRules = Ruling(royal, home), partnerRules = Ruling(partner, other);
        PersonView mover = default;
        Kingdom destination = null;
        if (royalRules && !partnerRules) (mover, destination) = (partner, home);
        else if (partnerRules && !royalRules) (mover, destination) = (royal, other);
        else if (!royalRules && !partnerRules)
            (mover, destination) = !royal.Male ? (royal, other) : (partner, home);
        if (mover.Exists && destination?.capital != null) Relocate(mover, destination);
        double now = World.world.getCurWorldTime();
        bool bound = Binds(home, other, royalRules || partnerRules);
        CasteSystem.OnWed(home, royal, royalRules, other, partner, partnerRules);
        if (bound)
        {
            home.GetOrCreate().marriage_pacts[other.id] = now;
            other.GetOrCreate().marriage_pacts[home.id] = now;
        }
        if (!log) return true;
        string text = string.Format(LM.Get(bound ? "royal_marriage_history" : "royal_marriage_cadet_history"), home.GetKingdomName(), royal.Name,
            other.GetKingdomName(), partner.Name);
        TranslateHelper.LogEventMessage(text, home);
        Empire otherEmpire = other.GetEmpire();
        if (otherEmpire != null && otherEmpire != home.GetEmpire()) otherEmpire.RecordHistory(directContent: text);
        return true;
    }

    // 按人搬去对方国家：有实体的照实体；没有实体的在任的官先卸任(城主之位同样是官职)，族谱记的城改成对方都城
    private static void Relocate(PersonView mover, Kingdom destination)
    {
        if (mover.Body != null)
        {
            Relocate(mover.Body, destination);
            return;
        }
        OfficeObject held = mover.CurrentOffice;
        if (held != null && held.ThroneRealm == null)
        {
            OfficeIdentity identity = mover.Id > 0 ? PersonExtras.Get(mover.Id)?.officeIdentity : null;
            if (identity != null && identity.GetOfficeId() == held.OfficeID) identity.RemoveOffice();
            else held.RemoveActor();
        }
        mover.MoveTo(destination.capital);
    }

    private static void Marry(Kingdom home, Actor royal, Kingdom other, Actor partner, bool log = true)
    {
        PersonalClanIdentity a = royal.GetPersonalIdentity(), b = partner.GetPersonalIdentity();
        if (a == null || b == null) return;
        // 正室：由本宗承嗣的一方(男系宗族的男方、女系宗族的女方)娶(招)；鳏寡的先清掉已故配偶的记录
        bool aHeads = a.IsHeirPriority();
        PersonalClanIdentity head = aHeads ? a : b;
        Actor spouse = aHeads ? partner : royal;
        if (head.hasLover() && head.IsFreeToMarry(-2L)) head.lover = (-1L, -1L);
        head.setLover(spouse);
        if (!head.hasLover()) return;
        royal.setLover(partner);
        partner.setLover(royal);
        // 谁去谁的国家
        bool royalRules = Ruling(royal, home), partnerRules = Ruling(partner, other);
        Actor mover = null;
        Kingdom destination = null;
        if (royalRules && !partnerRules) (mover, destination) = (partner, home);
        else if (partnerRules && !royalRules) (mover, destination) = (royal, other);
        else if (!royalRules && !partnerRules)
            (mover, destination) = royal.isSexFemale() ? (royal, other) : (partner, home);
        if (mover != null && destination?.capital != null) Relocate(mover, destination);
        double now = World.world.getCurWorldTime();
        bool bound = Binds(home, other, royalRules || partnerRules);
        CasteSystem.OnWed(home, PersonView.Of(royal), royalRules, other, PersonView.Of(partner), partnerRules);
        if (bound)
        {
            home.GetOrCreate().marriage_pacts[other.id] = now;
            other.GetOrCreate().marriage_pacts[home.id] = now;
        }
        if (!log) return;
        string text = string.Format(LM.Get(bound ? "royal_marriage_history" : "royal_marriage_cadet_history"), home.GetKingdomName(), royal.getName(),
            other.GetKingdomName(), partner.getName());
        TranslateHelper.LogEventMessage(text, home);
        Empire otherEmpire = other.GetEmpire();
        if (otherEmpire != null && otherEmpire != home.GetEmpire()) otherEmpire.RecordHistory(directContent: text);
    }

    private static void Relocate(Actor mover, Kingdom destination)
    {
        if (mover.IsOnOffice())
        {
            mover.GetOffice()?.RemoveActor();
            mover.EndOffice();
        }
        CityLeaderSummon.StepDown(mover);
        mover.removeFromArmy();
        mover.joinKingdom(destination);
        mover.joinCity(destination.capital);
    }

    #endregion

    #region 姻亲之国

    // 二十年内的姻亲：互不开战(EmpireCraftPlotsAddition、WarTargetPatch、FeudalVassalService)
    public static bool Allied(Kingdom a, Kingdom b)
    {
        if (a?.data == null || b?.data == null || a == b) return false;
        return Pact(a, b) || Pact(Core(a), Core(b));
    }

    private static Kingdom Core(Kingdom kingdom) => kingdom.GetEmpire()?.CoreKingdom ?? kingdom;

    private static bool Pact(Kingdom a, Kingdom b)
    {
        if (a?.data == null || b?.data == null || a == b) return false;
        var pacts = a.GetOrCreate().marriage_pacts;
        if (pacts == null || !pacts.TryGetValue(b.id, out double since)) return false;
        if (Date.getYearsSince(since) < PactYears && !b.isRekt()) return true;
        pacts.Remove(b.id);
        return false;
    }

    // 背约：两国的婚约作废(见 SteppeContest.BreakPact)
    public static void Dissolve(Kingdom a, Kingdom b)
    {
        a?.GetOrCreate().marriage_pacts?.Remove(b.id);
        b?.GetOrCreate().marriage_pacts?.Remove(a.id);
    }

    // 两国的婚约还余几年(没有、已过期为 0；只看)
    public static int PactLeft(Kingdom a, Kingdom b) =>
        a?.data != null && b?.data != null && a != b && !b.isRekt() && a.GetOrCreate().marriage_pacts is { } pacts && pacts.TryGetValue(b.id, out double since)
            ? Mathf.Max(0, PactYears - Date.getYearsSince(since)) : 0;

    // 姻亲之国遭外敌攻打：可能出兵相助(WarPatch.new_war)
    public static void OnWarStarted(War war)
    {
        Kingdom defender = war?.main_defender, attacker = war?.main_attacker;
        var pacts = defender?.data == null ? null : defender.GetOrCreate().marriage_pacts;
        if (pacts == null || pacts.Count == 0 || attacker == null) return;
        foreach (long id in pacts.Keys.ToList())
        {
            Kingdom ally = World.world.kingdoms.get(id);
            if (ally?.data == null || ally.isRekt() || !Pact(defender, ally) || ally == attacker || war.hasKingdom(ally) ||
                Allied(ally, attacker) || ally.isInWarWith(attacker) || UnityEngine.Random.value >= AidChance) continue;
            war.joinDefenders(ally);
            TranslateHelper.LogEventMessage(string.Format(LM.Get("royal_marriage_aid_history"), ally.GetKingdomName(),
                defender.GetKingdomName()), ally);
        }
    }

    #endregion

    #region 宣称

    // 两国君主是隔 ClaimDistance 代以内的血亲(沿父母、子女走，含外嫁女子的后代)：claimant 对 target 的王位有宣称。
    // 挑开战目标时各国每隔几秒就要对每个邻国查一次：同一对君主一分钟内直接用上次的结果
    private static readonly Dictionary<(long, long), (bool claim, float at)> ClaimCache = new();
    private const float ClaimCacheSeconds = 60f;

    public static bool HasClaim(Kingdom claimant, Kingdom target)
    {
        // 立约弃了权的年限内不算(见 ClaimRenunciation)
        if (ClaimRenunciation.Binds(claimant, target)) return false;
        // 两国之君按人认(血缘只看族谱，用不着实体)
        PersonView a = claimant.RulerPerson(), b = target.RulerPerson();
        if (!a.Exists || !b.Exists || a.Id == b.Id) return false;
        var key = (a.Id, b.Id);
        float now = Time.unscaledTime;
        if (ClaimCache.TryGetValue(key, out var cached) && now - cached.at < ClaimCacheSeconds && now >= cached.at)
            return cached.claim;
        if (ClaimCache.Count > 4000) ClaimCache.Clear();
        using var timing = FrameProfiler.Measure("联姻·继承宣称");
        int distance = BloodDistance(a.Identity, b.Identity, ClaimDistance);
        bool claim = distance > 0 && distance <= ClaimDistance;
        ClaimCache[key] = (claim, now);
        return claim;
    }

    // 血缘远近(沿父母、子女走的步数，找不到为 -1)
    public static int BloodDistance(PersonalClanIdentity from, PersonalClanIdentity to, int limit)
    {
        if (from == null || to == null) return -1;
        if (from.id == to.id) return 0;
        var seen = new HashSet<long> { from.id };
        var frontier = new List<PersonalClanIdentity> { from };
        for (int depth = 1; depth <= limit && frontier.Count > 0; depth++)
        {
            var next = new List<PersonalClanIdentity>();
            foreach (PersonalClanIdentity person in frontier)
                foreach (long id in Relatives(person))
                {
                    if (!seen.Add(id)) continue;
                    if (id == to.id) return depth;
                    PersonalClanIdentity relative = SpecificClanManager.getPerson(id);
                    if (relative != null) next.Add(relative);
                }
            if (seen.Count > 2000) break;
            frontier = next;
        }
        return -1;
    }

    // 外家入继：从先君出发沿父母、子女找血亲，近的在前(同样近的成年人在前、年长的在前)
    // bloodOnly：往下走过就不再往上——不经子女走到配偶和配偶的娘家(那是姻亲，不是先君的血亲)
    public static IEnumerable<(PersonalClanIdentity person, int distance)> Cognates(PersonalClanIdentity origin, int limit, bool bloodOnly = false)
    {
        if (origin == null) yield break;
        var seen = new HashSet<long> { origin.id };
        var below = new HashSet<long>();
        var frontier = new List<PersonalClanIdentity> { origin };
        for (int depth = 1; depth <= limit && frontier.Count > 0; depth++)
        {
            var next = new List<PersonalClanIdentity>();
            foreach (PersonalClanIdentity person in frontier)
                foreach (long id in Relatives(person))
                {
                    bool up = id == person.father || id == person.mother;
                    if (bloodOnly && up && below.Contains(person.id) || !seen.Add(id)) continue;
                    if (!up) below.Add(id);
                    PersonalClanIdentity relative = SpecificClanManager.getPerson(id);
                    if (relative != null) next.Add(relative);
                }
            foreach (PersonalClanIdentity relative in next.Where(person => person.is_alive && !person.is_concubine)
                         .OrderByDescending(person => person.age >= 18).ThenByDescending(person => person.age))
                yield return (relative, depth);
            if (seen.Count > 2000) yield break;
            frontier = next;
        }
    }

    private static IEnumerable<long> Relatives(PersonalClanIdentity person)
    {
        if (person.father > 0) yield return person.father;
        if (person.mother > 0) yield return person.mother;
        foreach (long child in person.children ?? new List<long>()) yield return child;
    }

    #endregion
}
