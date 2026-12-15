using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using UnityEngine;
using Random = UnityEngine.Random;

namespace EmpireCraft.Scripts.GeneralSystems;

// 派系的名字会变(用户 2026-12-15 "朝堂一直都是这几个""派系名字"，选"修根因+派系常变")：
//   · 首领得势：学说朋党的首领是朝中名望最高的几位派系首领之一、这一派占到一成五，每年一成五机会时人以首领之姓
//     称这一派"某党"，以后首领换人跟着改(FactionEditor.NameLeader)；
//   · 随时代与朝代：常设的身份派与儒家一派按本朝所处的时代换叫法(青铜时公室、卿族、寺人，铁器时中朝、门阀、宦官，
//     中古时近臣、士族、北司，火药时天子近臣、缙绅、阉党……见 CliqueRules.json era_labels)，同一时代有几种叫法的
//     按朝代挑一种，所以换了朝代也可能换个叫法。只改还叫默认名的(模板名、学说称号、各时代叫法)，手改的、
//     以首领之姓或籍贯称"某党"的不动。
public static partial class CliqueSystem
{
    private const float LeaderNameChance = 0.15f, LeaderNameRatio = 15f;
    private const int LeaderNameTopLeaders = 2;

    private static void TryLeaderName(Empire empire, Regime regime)
    {
        if (Random.value >= LeaderNameChance) return;
        List<FixedFaction> cliques = Cliques(regime);
        // 朝中名望最高的几位派系首领
        var top = new HashSet<long>(cliques.Select(clique => clique.GetLeaderPerson()).Where(leader => leader.Alive)
            .OrderByDescending(leader => leader.Renown).Take(LeaderNameTopLeaders).Select(leader => leader.Id));
        string culture = CultureOf(empire);
        foreach (FixedFaction school in Schools(regime).OrderByDescending(clique => Ratio(empire, clique)))
        {
            if (school.NameMode == FactionEditor.NameLeader || !Settled(school) || Ratio(empire, school) < LeaderNameRatio) continue;
            if (!DefaultNamed(empire, regime, school, culture)) continue;
            PersonView leader = school.GetLeaderPerson();
            if (!leader.Alive || !top.Contains(leader.Id)) continue;
            string name = FactionEditor.LeaderName(school);
            if (string.IsNullOrEmpty(name) || regime.GetPlayerFactions().Any(other => other != school && other?.Name == name)) continue;
            string old = school.Name;
            school.NameMode = FactionEditor.NameLeader;
            school.Name = name;
            Record(empire, string.Format(LM.Get("clique_leader_named_history"), old, leader.Name, name), leader);
            return;
        }
    }

    private static void EraNames(Empire empire, Regime regime)
    {
        string set = SetOf(empire), culture = CultureOf(empire);
        int tier = string.IsNullOrEmpty(culture) ? 0 : TechnologySystem.GetEraTier(culture);
        var renamed = new List<string>();
        foreach (FixedFaction clique in Cliques(regime))
        {
            Dictionary<string, List<string>> byEra = CliqueRules.EraLabels(set, clique.Ideology);
            if (byEra == null || byEra.Count == 0 || clique.NameMode == FactionEditor.NameLeader) continue;
            if (!DefaultNamed(empire, regime, clique, culture)) continue;
            List<string> labels = EraList(byEra, tier);
            if (labels == null || labels.Count == 0) continue;
            string name = LM.Get("clique_era_" + labels[DynastyPick(empire, tier, labels.Count)]);
            if (string.IsNullOrEmpty(name) || name == clique.Name ||
                regime.GetPlayerFactions().Any(other => other != clique && other?.Name == name)) continue;
            renamed.Add(string.Format(LM.Get("clique_era_renamed_item"), clique.Name, name));
            clique.Name = name;
        }
        if (renamed.Count > 0)
            Record(empire, string.Format(LM.Get("clique_era_renamed_history"), string.Join(LM.Get("clique_era_renamed_sep"), renamed)),
                default(PersonView));
    }

    // 新立的派按本朝当下的叫法起名(没配、或那个名字已被占用的为空，照旧按学说称号)
    private static string EraName(Empire empire, Regime regime, PartyIdeology ideology)
    {
        string culture = CultureOf(empire);
        Dictionary<string, List<string>> byEra = CliqueRules.EraLabels(SetOf(empire), ideology);
        if (byEra == null || byEra.Count == 0) return null;
        int tier = string.IsNullOrEmpty(culture) ? 0 : TechnologySystem.GetEraTier(culture);
        List<string> labels = EraList(byEra, tier);
        if (labels == null || labels.Count == 0) return null;
        string name = LM.Get("clique_era_" + labels[DynastyPick(empire, tier, labels.Count)]);
        return string.IsNullOrEmpty(name) || regime.GetPlayerFactions().Any(other => other?.Name == name) ? null : name;
    }

    // 不到最低一档的按最低一档，中间缺的按低一档
    private static List<string> EraList(Dictionary<string, List<string>> byEra, int tier)
    {
        List<string> best = null;
        int bestTier = int.MinValue, lowestTier = int.MaxValue;
        List<string> lowest = null;
        foreach (KeyValuePair<string, List<string>> pair in byEra)
        {
            if (!int.TryParse(pair.Key, out int key)) continue;
            if (key <= tier && key > bestTier) (best, bestTier) = (pair.Value, key);
            if (key < lowestTier) (lowest, lowestTier) = (pair.Value, key);
        }
        return best ?? lowest;
    }

    // 同一朝代(帝国与皇族)同一时代固定挑一种(以前带上王朝名，王朝名时有时无，叫法来回换)
    private static int DynastyPick(Empire empire, int tier, int count)
    {
        unchecked
        {
            long clan = empire.data?.empire_specific_clan ?? 0L;
            int hash = (int)empire.getID() * 31 + (int)(clan ^ (clan >> 32)) * 131 + tier * 7919;
            return (hash & int.MaxValue) % count;
        }
    }

    // 还叫默认名：政体模板里的名字、这一学说的称号、各时代各种叫法
    private static bool DefaultNamed(Empire empire, Regime regime, FixedFaction clique, string culture)
    {
        string name = clique.Name;
        if (string.IsNullOrEmpty(name)) return true;
        if (regime.Factions != null && regime.Factions.Any(template => template?.Name == name)) return true;
        if (name == CultureDoctrines.Label(clique.Ideology, culture)) return true;
        Dictionary<string, List<string>> byEra = CliqueRules.EraLabels(SetOf(empire), clique.Ideology);
        return byEra != null && byEra.Values.Any(list => list != null && list.Any(key => LM.Get("clique_era_" + key) == name));
    }
}
