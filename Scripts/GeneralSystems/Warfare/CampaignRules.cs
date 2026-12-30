using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;

namespace EmpireCraft.Scripts.GeneralSystems;

// 战役档案怎么记、怎么判、留多少(数值在根目录 BattleRules.json 的 campaign_* 几条)。只认数据，不碰世界对象
public static class CampaignRules
{
    public const long Militia = -2L;

    // 到场的一支：这个月月初多少人，打完多少人
    public struct Present
    {
        public CampaignCorps corps;
        public int before, after;
    }

    // 记一个月
    public static void Month(Campaign battle, double now, IReadOnlyList<Present> present, int verdict, bool siege, int most)
    {
        battle.at ??= new List<double>();
        battle.corps ??= new List<CampaignCorps>();
        battle.months++;
        battle.last = now;
        battle.verdict = verdict;
        battle.siege |= siege;
        int attack = 0, defend = 0;
        foreach (Present item in present)
        {
            if (item.corps.attacking) attack += item.before;
            else defend += item.before;
        }
        if (battle.months == 1)
        {
            battle.first_attack = attack;
            battle.first_defend = defend;
        }
        battle.peak_attack = Math.Max(battle.peak_attack, attack);
        battle.peak_defend = Math.Max(battle.peak_defend, defend);
        // 几个月一格的，凑满了才添新的一格
        bool column = (battle.months - 1) % Math.Max(1, battle.step) == 0;
        if (column) battle.at.Add(now);
        int at = battle.at.Count - 1;
        foreach (Present item in present)
        {
            CampaignCorps corps = battle.corps.Find(other => other.id == item.corps.id && other.attacking == item.corps.attacking);
            if (corps == null) battle.corps.Add(corps = item.corps);
            while (corps.men.Count <= at) corps.men.Add(0);
            // 格子中途才到的也算在这一格
            if (column || corps.men[at] == 0) corps.men[at] = item.before;
            int lost = Math.Max(0, item.before - item.after);
            corps.lost += lost;
            corps.left = item.after;
            if (corps.attacking) battle.lost_attack += lost;
            else battle.lost_defend += lost;
        }
        if (battle.at.Count > Math.Max(4, most)) Halve(battle);
    }

    // 太长了：两格并一格，中途到的不能并没了
    public static void Halve(Campaign battle)
    {
        int count = battle.at.Count;
        battle.step *= 2;
        battle.at = Enumerable.Range(0, (count + 1) / 2).Select(i => battle.at[i * 2]).ToList();
        foreach (CampaignCorps corps in battle.corps)
        {
            int Of(int i) => i < corps.men.Count ? corps.men[i] : 0;
            corps.men = Enumerable.Range(0, (count + 1) / 2).Select(i => Of(i * 2) > 0 ? Of(i * 2) : Of(i * 2 + 1)).ToList();
        }
    }

    // 一共几个人在第 column 格
    public static int Men(Campaign battle, bool attacking, int column) =>
        battle.corps?.Where(corps => corps.attacking == attacking && column < corps.men.Count).Sum(corps => corps.men[column]) ?? 0;

    // 结果：1 攻方胜、-1 守方胜、0 罢兵；还在打的看 end
    public static int Result(Campaign battle) => battle.taken ? 1 : battle.verdict;

    // 以少胜多：赢的一边到场最多时不到对面的 few 成
    public static bool Upset(Campaign battle, float few)
    {
        int result = Result(battle);
        if (battle.end < 0d || result == 0) return false;
        int own = result > 0 ? battle.peak_attack : battle.peak_defend, foe = result > 0 ? battle.peak_defend : battle.peak_attack;
        return own > 0 && own < foe * few;
    }

    // 有多要紧：人多的、破了城的、以少胜多的先留
    public static float Weight(Campaign battle, float few) =>
        (battle.peak_attack + battle.peak_defend) * (battle.taken ? 2f : 1f) * (Upset(battle, few) ? 2f : 1f);

    // 收场：小仗只留摘要
    public static void Close(Campaign battle, double now, int detailMen, float few)
    {
        battle.end = now;
        if (Weight(battle, few) < detailMen) Strip(battle);
    }

    public static void Strip(Campaign battle)
    {
        battle.at = null;
        battle.corps = null;
    }

    // 封顶：一场仗至多几役、天下至多几场仗、几役留逐月兵力；先去掉不要紧的，没打完的不动
    public static void Trim(List<CampaignWar> wars, int perWar, int most, int details, float few)
    {
        foreach (CampaignWar war in wars)
            if (war.battles.Count > perWar)
                foreach (Campaign extra in war.battles.Where(battle => battle.end >= 0d).OrderBy(battle => Weight(battle, few)).Take(war.battles.Count - perWar).ToList())
                    war.battles.Remove(extra);
        if (wars.Count > most)
            foreach (CampaignWar extra in wars.Where(war => war.end >= 0d).OrderBy(war => war.battles.Sum(battle => Weight(battle, few))).Take(wars.Count - most).ToList())
                wars.Remove(extra);
        List<Campaign> kept = wars.SelectMany(war => war.battles).Where(battle => battle.corps != null && battle.end >= 0d).ToList();
        if (kept.Count > details)
            foreach (Campaign extra in kept.OrderBy(battle => Weight(battle, few)).Take(kept.Count - details)) Strip(extra);
    }
}
