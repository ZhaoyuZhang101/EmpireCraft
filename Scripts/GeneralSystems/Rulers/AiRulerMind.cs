#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.GeneralSystems;

// AI 君主的人格、记忆与一生(用户 2026-12-19"君主有人格和记忆""一生有故事")：
//   · 性格「随本人」：照在位君主的特质、年纪说他的性情，好战与否也照特质(见 AiRulerBook 挑战事目标)；
//   · 记着的事：谁夺过城、谁犯过境、谁结过盟发过兵、立过什么誓。日久淡去(誓言不淡)，换了君主旧恨成了先君遗恨；
//   · 一生关口：即位、大婚、得子、兴兵、崩，本人的一句话由下一回问时补上(见 AiRulerLife)。
// 每月一回、只看本国，读世界在主线程
public static class AiRulerMind
{
    private const double Year = 60d;
    private static AiRulerRules Rules => AiRulerBook.Rules;
    private static AiRulerLively Set => Rules.lively;
    private static string Say(string key, params object[] args) => AiRulerBrief.Say(key, args);

    // ───────── 人格 ─────────
    // 本人性情的说法(随本人时也算好战与否)
    public static string Persona(AiRulerSeat seat, Kingdom realm)
    {
        PersonView ruler = realm.RulerPerson();
        if (!ruler.Alive) return "";
        List<string> traits = ruler.Traits().ToList();
        int warlike = traits.Count(Set.warlike_traits.Contains) - traits.Count(Set.meek_traits.Contains);
        seat.self_warlike = warlike > 0;
        string words = string.Join(NeoModLoader.General.LM.Get("list_separator"), traits.Where(Set.traits.ContainsKey).Select(trait => Set.traits[trait]).Distinct().Take(6));
        string age = ruler.Age < 25 ? Say("young") : ruler.Age < 55 ? Say("prime") : Say("old");
        return Say("mind_self", ruler.Name, ruler.Age, age, words.Length == 0 ? Say("trait_none") : words, AiRulerBrief.SexOf(ruler));
    }

    // ───────── 每月 ─────────
    public static void Month(AiRulerSeat seat, Kingdom realm)
    {
        double now = World.world.getCurWorldTime();
        PersonView ruler = realm.RulerPerson();
        if (ruler.Alive && ruler.Id >= 0 && ruler.Id != seat.mind_ruler)
        {
            if (seat.mind_ruler >= 0) Inherit(seat, realm, ruler);
            seat.mind_ruler = ruler.Id;
            (seat.spouse, seat.kids) = (Spouse(ruler).Id, Kids(ruler));
        }
        else if (ruler.Alive && seat.story)
        {
            PersonView spouse = Spouse(ruler);
            if (spouse.Alive && spouse.Id != seat.spouse && seat.spouse >= -1) Moment(seat, realm, "marry", spouse);
            seat.spouse = spouse.Alive ? spouse.Id : -1L;
            int kids = Kids(ruler);
            if (seat.kids >= 0 && kids > seat.kids && Newest(ruler) is { } child) Moment(seat, realm, "birth", PersonView.Of(child));
            seat.kids = kids;
        }
        if (!seat.mind) return;
        Watch(seat, realm, now);
        Vows(seat, realm, now);
        // 淡到没了的、多出来的去掉(誓言在行的留着)
        seat.memories.RemoveAll(memory => Weight(memory, now) <= 0);
        while (seat.memories.Count > Set.memories)
            seat.memories.Remove(seat.memories.Where(memory => memory.kind != "vow" || memory.state != AiRulerTrack.Going).OrderBy(memory => Weight(memory, now)).ThenBy(memory => memory.at).First());
        if (seat.moments.Count > Set.moments_kept) seat.moments.RemoveRange(0, seat.moments.Count - Set.moments_kept);
    }

    // 失城、犯境、结盟、来援
    private static void Watch(AiRulerSeat seat, Kingdom realm, double now)
    {
        var held = new HashSet<long>(realm.cities.Where(city => city?.data != null).Select(city => city.data.id));
        foreach (long id in seat.held)
        {
            if (held.Contains(id)) continue;
            City city = World.world.cities.get(id);
            Kingdom taker = city?.data == null || city.isRekt() ? null : city.kingdom;
            if (taker?.data == null || taker == realm || taker.isRekt() || taker.IsInSameEmpire(realm)) continue;
            Remember(seat, realm, "grudge", taker, F("mind_took", city.GetCityName()), city.data.id == seat.capital ? 3 : 2, city.data.id);
        }
        // 夺回来的：那份旧恨了结
        foreach (long id in held.Where(id => !seat.held.Contains(id)))
            seat.memories.RemoveAll(memory => memory.kind == "grudge" && memory.city == id);
        seat.held = held.ToList();
        foreach (War war in realm.getWars())
        {
            if (war?.data == null || war.hasEnded()) continue;
            if (war.main_defender == realm && war.main_attacker?.data != null && !seat.wars.Contains(war.data.id))
                Remember(seat, realm, "grudge", war.main_attacker, F("mind_invaded"), 2);
            // 不在同盟里也来援的
            if (war.main_defender == realm)
                foreach (Kingdom friend in war._list_defenders)
                    if (friend?.data != null && friend != realm && !seat.allies.Contains(friend.id) && !friend.IsInSameEmpire(realm))
                        Remember(seat, realm, "favor", friend, F("mind_aided"), 2);
        }
        var allies = realm.hasAlliance() ? realm.getAlliance().kingdoms_list.Where(other => other?.data != null && other != realm).Select(other => other.id).ToList() : new List<long>();
        foreach (long id in allies.Where(id => !seat.allies.Contains(id)))
            if (World.world.kingdoms.get(id) is { } ally) Remember(seat, realm, "favor", ally, F("mind_allied"), 1);
        seat.allies = allies;
    }

    // 誓言：夺回立誓时对方握着的城之一、对方亡了就算偿；期满没偿的落空，记一份愧
    private static void Vows(AiRulerSeat seat, Kingdom realm, double now)
    {
        foreach (AiRulerMemory vow in seat.memories.Where(memory => memory.kind == "vow" && memory.state == AiRulerTrack.Going).ToList())
        {
            Kingdom foe = World.world.kingdoms.get(vow.target);
            bool gone = foe?.data == null || foe.isRekt();
            bool kept = vow.how switch
            {
                "take" => gone || vow.cities.Any(id => World.world.cities.get(id)?.kingdom == realm),
                _ => gone
            };
            if (kept)
            {
                Close(vow, AiRulerTrack.Done, realm, now);
                continue;
            }
            // 不与之和的(立誓时正在打)：中途罢了兵就落空，打到期满算守住
            bool broke = vow.how == "peace" && !realm.isInWarWith(foe);
            if (!broke && now - vow.at < Set.vow_years * Year) continue;
            bool held = !broke && vow.how is "peace" or "other";
            Close(vow, held ? AiRulerTrack.Done : AiRulerTrack.Failed, realm, now);
            if (!held) Remember(seat, realm, "shame", foe, F("mind_vow_failed", vow.text), 2);
        }
    }

    private static void Close(AiRulerMemory vow, int state, Kingdom realm, double now)
    {
        vow.state = state;
        vow.closed = now;
        vow.era = AiRulerBrief.YearText(realm);
    }

    // 换了君主：今上亲历的旧恨成了先君遗恨(轻一分)，恩义轻一分，誓言在行的成了先君遗志，愧不传
    private static void Inherit(AiRulerSeat seat, Kingdom realm, PersonView ruler)
    {
        double now = World.world.getCurWorldTime();
        foreach (AiRulerMemory memory in seat.memories.ToList())
        {
            if (!memory.lord) continue;
            int weight = Weight(memory, now);
            switch (memory.kind)
            {
                case "grudge":
                    (memory.kind, memory.lord, memory.weight, memory.at) = ("elder", false, Math.Max(1, weight - 1), now);
                    break;
                case "favor":
                    (memory.lord, memory.weight, memory.at) = (false, weight - 1, now);
                    break;
                case "vow" when memory.state == AiRulerTrack.Going:
                    (memory.lord, memory.at) = (false, now);
                    break;
                default:
                    seat.memories.Remove(memory);
                    break;
            }
        }
        seat.memories.RemoveAll(memory => memory.weight <= 0 && memory.kind != "vow");
        if (seat.story) Moment(seat, realm, "throne", default);
    }

    // ───────── 记一件事 ─────────
    // 同一国同一类的并作一份：取重的、日子从今天算
    public static void Remember(AiRulerSeat seat, Kingdom realm, string kind, Kingdom other, string text, int weight, long city = -1L)
    {
        if (!seat.mind || other?.data == null) return;
        double now = World.world.getCurWorldTime();
        AiRulerMemory same = seat.memories.Find(memory => memory.kind == kind && memory.target == other.id && memory.lord && (city < 0 || memory.city == city || memory.city < 0));
        if (same != null)
        {
            (same.weight, same.at, same.text, same.era) = (Math.Min(3, Math.Max(Weight(same, now), weight) + (same.text == text ? 0 : 1)), now, text, AiRulerBrief.YearText(realm));
            if (city >= 0) same.city = city;
            return;
        }
        seat.memories.Add(new AiRulerMemory
        {
            kind = kind, target = other.id, text = text, weight = Math.Max(1, Math.Min(3, weight)), at = now, city = city, era = AiRulerBrief.YearText(realm), lord = true
        });
    }

    // 立誓(AI 回话里的 vows)：夺地的记下对方眼下握着的、挨着本国的城
    public static void Vow(AiRulerSeat seat, Kingdom realm, long target, string how, string text)
    {
        Kingdom foe = World.world.kingdoms.get(target);
        if (!seat.mind || foe?.data == null || foe.isRekt() || foe == realm) return;
        if (seat.memories.Count(memory => memory.kind == "vow" && memory.state == AiRulerTrack.Going) >= Set.vows) return;
        if (seat.memories.Exists(memory => memory.kind == "vow" && memory.state == AiRulerTrack.Going && memory.target == target && memory.how == how)) return;
        // 不与之和要正在打
        if (how == "peace" && !realm.isInWarWith(foe)) return;
        var cities = new List<long>(seat.memories.Where(memory => memory.target == target && memory.city >= 0).Select(memory => memory.city));
        if (how == "take")
            cities.AddRange(foe.cities.Where(city => city?.data != null && city.neighbours_cities?.Any(near => near?.kingdom == realm) == true).Select(city => city.data.id));
        seat.memories.Add(new AiRulerMemory
        {
            kind = "vow", how = how, target = target, text = text, weight = 3, at = World.world.getCurWorldTime(), era = AiRulerBrief.YearText(realm), state = AiRulerTrack.Going,
            lord = true, cities = cities.Distinct().ToList()
        });
    }

    // 记着的事眼下多重(誓言不淡，先君遗恨淡得慢)
    public static int Weight(AiRulerMemory memory, double now) => memory.kind == "vow" ? memory.weight
        : AiRulerRules.Fade(memory.weight, (now - memory.at) / Year, memory.kind == "elder" ? Set.elder_fade_years : Set.fade_years);

    // ───────── 一生关口 ─────────
    public static AiRulerMoment Moment(AiRulerSeat seat, Kingdom realm, string kind, PersonView other, string about = "")
    {
        if (!seat.story) return null;
        PersonView ruler = realm.RulerPerson();
        var moment = new AiRulerMoment
        {
            no = seat.moments.Count == 0 ? 1 : seat.moments.Max(one => one.no) + 1, kind = kind, person = ruler.Identity?.id ?? -1L, other = other.Identity?.id ?? -1L,
            other_name = other.Exists ? other.Name : about, at = World.world.getCurWorldTime(), era = AiRulerBrief.YearText(realm)
        };
        moment.text = F("moment_" + kind, ruler.Name, moment.other_name);
        seat.moments.Add(moment);
        return moment;
    }

    // 还等着本人一句话的关口(新的在前，至多三件)
    public static List<AiRulerMoment> Waiting(AiRulerSeat seat) =>
        seat.moments.Where(moment => moment.line.Length == 0 && World.world.getCurWorldTime() - moment.at < Year * 2).Reverse().Take(3).ToList();

    // ───────── 国情 ─────────
    public static IEnumerable<string> Brief(AiRulerSeat seat, Kingdom realm)
    {
        double now = World.world.getCurWorldTime();
        string self = Persona(seat, realm);
        if (self.Length > 0) yield return self;
        (int anger, int pride, int fear) = Mood(seat, realm);
        yield return Say("mind_heart", anger, pride, fear, seat.heart.Length == 0 ? Say("none") : seat.heart);
        foreach (AiRulerMemory memory in seat.memories.Where(memory => memory.kind != "vow").OrderByDescending(memory => Weight(memory, now)).Take(Set.brief_memories))
            yield return Say("mind_memory", Line(memory), memory.lord ? Say("lord_self") : Say("lord_elder"), memory.era);
        foreach (AiRulerMemory vow in seat.memories.Where(memory => memory.kind == "vow").OrderBy(memory => memory.state).Take(Set.vows + 2))
            yield return Say("mind_vow", vow.state == AiRulerTrack.Going ? Say("vow_going") : vow.state == AiRulerTrack.Done ? Say("vow_done") : Say("vow_failed"), Line(vow), vow.era);
        if (seat.oracles.Count > 0) yield return Say("mind_faith", seat.faith);
    }

    // 「某国[K12]：夺我某城」
    public static string Line(AiRulerMemory memory)
    {
        if (memory.target < 0) return F("mind_kind_" + memory.kind) + "：" + memory.text;
        Kingdom other = World.world.kingdoms.get(memory.target);
        string name = other?.data != null ? AiRulerBrief.Plain(other.GetKingdomName()) : LM_("ai_ruler_mind_gone");
        return $"{name}[K{memory.target}]{F("mind_kind_" + memory.kind)}：{memory.text}";
    }

    public static (int anger, int pride, int fear) Mood(AiRulerSeat seat, Kingdom realm)
    {
        double now = World.world.getCurWorldTime();
        var weighed = seat.memories.Select(memory => (memory.kind, Weight(memory, now), memory.state));
        int lost = seat.memories.Count(memory => memory.kind == "grudge" && memory.city >= 0 && memory.lord);
        int total = Math.Max(1, realm.cities.Count + lost);
        return AiRulerRules.Mood(weighed, SurrenderSystem.Peril(realm) != null, lost / (float)total);
    }

    // ───────── 小工具 ─────────
    public static PersonView Spouse(PersonView ruler)
    {
        if (ruler.Body?.lover?.data != null && ruler.Body.lover.isAlive()) return PersonView.Of(ruler.Body.lover);
        PersonalClanIdentity self = ruler.Identity;
        if (self != null && self.hasLover() && SpecificClanManager.getPerson(self.lover.identity) is { is_alive: true } wife) return PersonView.Of(wife);
        return default;
    }

    private static int Kids(PersonView ruler) => RulerPersonText.Children(ruler).Count;

    private static PersonalClanIdentity Newest(PersonView ruler) => RulerPersonText.Children(ruler).LastOrDefault(child => child.is_alive);

    private static string F(string key, params object[] args) => string.Format(NeoModLoader.General.LM.Get("ai_ruler_" + key), args);

    private static string LM_(string key) => NeoModLoader.General.LM.Get(key);
}
#endif
