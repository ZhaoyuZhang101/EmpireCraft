using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 王位之争的数值与算法(根目录 ThroneWarRules.json)。算法只认数，不碰世界对象；用在哪里见 ThroneWarSystem
public sealed class ThroneWarRules
{
    public const string Title = "title", Church = "church", Tax = "tax", Kin = "kin";
    public const int Fight = 0, Yield = 1, Buyout = 2, Triumph = 3;
    public const int Lost = -1, Undecided = 0, Won = 1, Partition = 2, Settle = 3;

    // 至少几城的国才争得起来；同一国两回争位隔几年；几岁成年；至多几家；外家血亲隔几步以内
    public int min_cities = 3, cooldown_years = 15, adult_age = 18, most_claimants = 3, blood_steps = 4;
    // 站边几个月；第几个月起城主开始表态；领先第二名多少才算跟定
    public int rally_months = 12, decide_from = 3;
    public float decide_margin = 1f;
    // 每家每月向一位城主开价的机会；应了要价、同宗、本国与那家交好各加多少
    public float offer_chance = 0.35f, offer_weight = 2.5f, kin_weight = 3f, friend_weight = 1f;
    // 兵力每一点加多少(跟的人越多兵越多，给重了就一边倒)；各位城主自己的好恶最多差多少
    public float might_weight = 0.3f, taste_weight = 5f;
    // 坐着都城的一家开价的机会打几折
    public float seated_offers = 0.5f;
    // 别国之君拿得出几成兵、押注的邻国拿得出几成；一个邻国肯押注的机会；一家至多几国
    public float commit_foreign = 0.6f, commit_backer = 0.35f, backer_chance = 0.5f;
    public int most_backers = 2;
    // 与坐着都城的一家两相比：兵力不到几成让位，不到几成的别国之君肯拿钱弃权，到几成对方不战而让
    public float yield_below = 0.22f, buyout_below = 0.4f, triumph_from = 0.75f;
    // 打满几年强制了结；握着争位开始时几成的城算赢、握着几成可以分国
    public int war_years = 6;
    public float win_share = 0.6f, win_gain = 0.2f, keep_share = 0.3f;
    // 兑现一桩要价王权少几点；特许管几年；减税、教会免税之后收几成税
    public float promise_power = 5f;
    public int charter_years = 20;
    public float charter_tax = 0.75f, charter_church = 0.85f;

    // 起不起争端：先君的成年儿子(或孙子)照常即位的不争；没有儿女、幼主、女主才争
    public bool Contested(bool hasHeir, bool descendant, bool male, int age) => !hasHeir || !descendant || !male || age < adult_age;

    // ───── 筹码(0～3 点) ─────
    public static int Blood(bool descendant, int steps) => descendant ? 3 : steps <= 2 ? 2 : 1;
    public static int Will(bool lawful, bool designated) => designated ? 3 : lawful ? 2 : 0;
    public int Grown(bool male, int age) => age < adult_age ? 0 : male ? 3 : 2;
    // sameFaith：与本国同一信仰；blessed：教廷与他交好(没有教廷的看他是不是照法该立的)
    public static int Faith(bool sameFaith, bool blessed) => !sameFaith ? 0 : blessed ? 3 : 2;
    // 占最强一家的几成
    public static int Might(float mine, float most) => mine <= 0f || most <= 0f ? 0 : mine >= most * 0.85f ? 3 : mine >= most * 0.45f ? 2 : 1;

    // ───── 城主 ─────
    // 要什么：与某一家同宗的不要价；其余各人性情不同，按城的编号定死，不每月变卦
    public static string Want(bool kin, long seed) => kin ? Kin : (Math.Abs(seed) % 5) switch { 0 or 1 => Title, 2 or 3 => Tax, _ => Church };

    // 对一家的倾向(越大越跟)
    public float Lean(int blood, int will, int grown, int faith, int might, bool offered, bool kin, bool churchman) =>
        blood + will + grown + faith * (churchman ? 1.2f : 0.5f) + might * might_weight + (offered ? offer_weight : 0f) + (kin ? kin_weight : 0f);

    // 跟谁：领先第二名够多才跟，最后一个月不再观望；返回下标，-1 = 未定
    public int Side(IReadOnlyList<float> leans, int month)
    {
        if (leans.Count == 0 || month < decide_from) return -1;
        int best = 0;
        for (int i = 1; i < leans.Count; i++)
            if (leans[i] > leans[best]) best = i;
        float second = leans.Where((_, i) => i != best).DefaultIfEmpty(float.MinValue).Max();
        return month >= rally_months || leans[best] - second >= decide_margin ? best : -1;
    }

    // 倾向换成份额(画条用)
    public static float[] Shares(IReadOnlyList<float> leans)
    {
        float[] raised = leans.Select(lean => (float)Math.Exp(Math.Min(30f, lean) * 0.35f)).ToArray();
        float total = raised.Sum();
        return raised.Select(value => total <= 0f ? 0f : value / total).ToArray();
    }

    // ───── 站边期满：这一家怎么走 ─────
    // mine、theirs：他与坐着都城的一家的兵力；foreign：他是别国之君
    public int Course(float mine, float theirs, bool foreign, bool hasFollowers)
    {
        float share = mine + theirs <= 0f ? 0f : mine / (mine + theirs);
        // 没有城跟他：本国的拿什么起兵；别国之君自己有国，照兵力算
        if (!foreign && !hasFollowers || share < yield_below) return Yield;
        if (share >= triumph_from) return Triumph;
        return foreign && share < buyout_below ? Buyout : Fight;
    }

    // ───── 仗打到哪了 ─────
    // held：他那边握着争位开始时本国几成的城，start：开战时握着几成(得再打下一截才算赢)；capital：都城到手；alive：他那边还有地方打
    public int Progress(float held, float start, bool capital, bool alive, bool foreign, float years)
    {
        if (!alive) return Lost;
        if (capital || held >= Math.Max(win_share, Math.Min(0.95f, start + win_gain))) return Won;
        if (years < war_years) return Undecided;
        return held >= keep_share ? Partition : foreign ? Settle : Lost;
    }

    // ───── 胜面与结局 ─────
    public static float[] Odds(IReadOnlyList<float> forces)
    {
        float[] raised = forces.Select(force => (float)Math.Pow(Math.Max(0f, force), 1.5d)).ToArray();
        float total = raised.Sum();
        return raised.Select(value => total <= 0f ? forces.Count == 0 ? 0f : 1f / forces.Count : value / total).ToArray();
    }

    // 四种结局各几成：一家得位、两国共主、分国、赎买弃权。胜面拉得越开越容易分出胜负
    public static (float one, float union, float split, float bought) Endings(IReadOnlyList<float> odds, IReadOnlyList<bool> foreign)
    {
        if (odds.Count == 0) return (0f, 0f, 0f, 0f);
        float[] sorted = odds.OrderByDescending(value => value).ToArray();
        float clear = Math.Min(1f, 0.5f + (sorted[0] - (sorted.Length > 1 ? sorted[1] : 0f)));
        float outside = odds.Where((_, i) => foreign[i]).Sum();
        return (clear * (1f - outside), clear * outside, (1f - clear) * (1f - outside), (1f - clear) * outside);
    }

    public float TaxFactor(string charter) => charter == Tax ? charter_tax : charter == Church ? charter_church : 1f;

    public const string FileName = "ThroneWarRules.json";
    private static ThroneWarRules _config;

    public static ThroneWarRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<ThroneWarRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][王位之争] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new ThroneWarRules();
        }
    }
}
