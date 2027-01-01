using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 等级会议的数值与算法(根目录 EstatesRules.json)。算法只认数，不碰世界对象；用在哪里见 EstatesSystem
public sealed class EstatesRules
{
    public const int Nobles = 0, Clergy = 1, Burghers = 2, Count = 3;
    // 约章：同侪审判、不出国境作战、三年一会、教会免税、市政自理、加税须经会议
    public const string Peers = "peers", Abroad = "abroad", Regular = "regular", Church = "church", Towns = "towns", Consent = "consent";
    public const int Wait = 0, Grant = 1, Haggle = 2, Vote = 3, Force = 4, Dissolve = 5;
    public const int Parliament = -1, Shared = 0, Absolute = 1;

    // 至少几城；议几个月必见分晓；要几个月的岁入
    public int min_cities = 3, haggle_months = 6, ask_months = 10;
    // 为军费、为亏空、为新王即位开会各至少隔几年；"三年一会"的年数；教会免税管几年
    public int war_gap_years = 2, debt_gap_years = 4, crown_gap_years = 3, regular_years = 3, church_years = 20;
    // 肯不肯：底子、王权满时加多少、应了要价、本国挨打、君主贤愚、每违约一回少多少、要的钱每多一倍少多少
    public float base_support = 0.3f, power_support = 0.25f, grant_support = 0.45f, defence_support = 0.15f, quality_support = 0.1f,
        breach_support = 0.1f, burden_support = 0.2f;
    // 还价后少给几成(只一条要价的)
    public float haggle_cut = 0.75f;
    // 声势：强征一回涨多少，违着"加税须经会议"的、昏君强征的各乘多少；解散会议、逾期不开会涨多少；太平一年消多少；绝对王权遇上昏君一年涨多少
    public float force_anger = 35f, breach_factor = 1.6f, bad_factor = 1.4f, dissolve_anger = 8f, overdue_anger = 10f, calm_yearly = 4f, tyranny_yearly = 6f;
    // 强征之款没退、违约没补时声势每年只消这么多；平常的国王里几个有一个刚愎；声势到起兵的几成以上就不敢强征(平常的、刚愎昏暴的)；求款被否时平常的国王硬征的机会
    public float grudge_yearly = 1f, force_limit = 0.7f, stubborn_limit = 0.9f, refused_force = 0.4f;
    public int stubborn_one_in = 3;
    // 声势到几点起兵；城主的心思到几点入盟、动摇；拉拢管几年
    public float rise_at = 80f, join_at = 55f, waver_at = 40f;
    public int court_years = 5;
    // 内战赢了、输了王权差几点，倾向挪几点；每点让出去的权把王权的底子往下拉几点
    public float win_power = 15f, lose_power = 15f, sway_step = 15f, clause_drag = 0.6f;
    // 立约后的税与兵
    public float church_tax = 0.85f, towns_tax = 0.9f, parliament_tax = 1.1f, abroad_levy = 0.8f;
    // 决战：强征几回以后起兵的算议会、市民的城更肯跟着几分；得胜后审国王的机会、刚愎之君与每多强征一回各加几成；几成处死(其余流亡)
    public int parliament_defied = 2, commonwealth_years = 60, regicide_opinion = 25;
    public float parliament_towns = 20f, trial = 0.45f, trial_stubborn = 0.25f, trial_defied = 0.05f, execute = 0.5f, restore = 0.7f;
    // 宫廷：一年花几成岁入、养一年长几分、没钱养退几分、到几分算养成；养成了联盟声势一年少涨几分、各家起兵的心思减几分
    public float court_cost = 0.06f, court_gain = 8f, court_fade = 12f, court_full = 60f, court_calm = 6f, court_mind = 25f;

    // ───── 约章 ─────
    // 各级会要什么，先要的在前
    public static IReadOnlyList<string> Demands(int estate) => estate switch
    {
        Nobles => new[] { Abroad, Peers, Regular }, Clergy => new[] { Church }, _ => new[] { Towns, Consent }
    };

    public static int EstateOf(string clause) => clause switch { Church => Clergy, Towns or Consent => Burghers, _ => Nobles };

    // 应下一条，王权少几点
    public static float Cost(string clause) => clause switch { Consent => 6f, Peers => 5f, Abroad => 4f, Church => 2f, _ => 3f };

    // 还没得到的里面挑至多两条
    public static List<string> Wants(int estate, ICollection<string> held) => Demands(estate).Where(clause => !held.Contains(clause)).Take(2).ToList();

    // ───── 席位 ─────
    // 各级按户数分席，至少三席；没有来开会的那一级(市民未入席)给 0
    public static int[] Seats(IReadOnlyList<float> weights, int total = 30)
    {
        float sum = weights.Where(weight => weight > 0f).Sum();
        return weights.Select(weight => weight <= 0f || sum <= 0f ? 0 : Math.Max(3, (int)Math.Round(weight / sum * total))).ToArray();
    }

    // ───── 表决 ─────
    // 这一级里几成肯给。power：王权；scale：要的钱是原来的几倍；quality：-1 昏、0 中、1 明；breaches：违约几回
    public float Support(int estate, float power, bool granted, bool haggled, float scale, bool defending, int quality, int breaches, float league)
    {
        float share = base_support + Clamp01(power / 100f) * power_support + quality * quality_support - breaches * breach_support - (scale - 1f) * burden_support;
        if (granted) share += grant_support;
        if (haggled) share -= 0.05f;
        if (defending) share += defence_support;
        if (estate == Clergy) share += 0.08f;
        if (estate == Nobles) share -= Clamp01(league / 100f) * 0.2f;
        return Math.Max(0.02f, Math.Min(0.98f, share));
    }

    public static float Pass(float support) => Clamp01((support - 0.35f) / 0.3f);

    // 过几级才算通过：三级过两级；市民没入席时贵族、教士都得过
    public static int Needed(int estates) => 2;

    public static float Chance(IReadOnlyList<float> passes)
    {
        // counts[n] = 恰好 n 级通过的机会
        var counts = new float[passes.Count + 1];
        counts[0] = 1f;
        foreach (float pass in passes)
            for (int n = passes.Count; n >= 0; n--) counts[n] = counts[n] * (1f - pass) + (n > 0 ? counts[n - 1] * pass : 0f);
        return counts.Skip(Needed(passes.Count)).Sum();
    }

    // 各级出多少：合起来比要的略多一成，还过价的少给
    public float Offer(float weight, float total, bool cut) => (total <= 0f ? 0f : weight / total) * 1.1f * (cut ? haggle_cut : 1f);

    // ───── 国王拿主意 ─────
    // temper：-1 昏暴或刚愎、0 中主、1 明君(见 Stance)；grantable：还有没应的要价；canForce：不受"议会王权"所限
    public int Decide(int temper, float chance, int month, float league, bool canForce, bool grantable, bool haggleable)
    {
        if (month <= 0) return Wait;
        if (chance >= 0.65f) return Vote;
        // 昏暴之君没耐心：联盟还没成气候就强征
        if (temper < 0 && canForce && month >= 2 && Dares(temper, league)) return Force;
        if (temper == 0 && month == 1 && haggleable) return Haggle;
        if (grantable && month >= (temper > 0 ? 1 : 2)) return Grant;
        if (month < haggle_months) return Wait;
        return chance >= 0.35f ? Vote : canForce && temper <= 0 && Dares(temper, league) ? Force : Dissolve;
    }

    // 联盟的声势到了什么地步，还敢不敢强征
    public bool Dares(int temper, float league) => league < rise_at * (temper < 0 ? stubborn_limit : force_limit);

    // 国王的主张：昏暴的、平常国王里刚愎的 -1，明君 1，其余 0(幼主、庸弱之君不会刚愎)；seed 是各人的性情
    public int Stance(int temper, bool average, long seed) => temper == 0 && average && Math.Abs(seed * 37L % Math.Max(1, stubborn_one_in)) == 0L ? -1 : temper;

    // 求款被否，会不会索性硬征
    public float DefyChance(int stance, bool needy, float league) => !needy || stance > 0 || !Dares(stance, league) ? 0f : stance < 0 ? 1f : refused_force;

    // ───── 联盟 ─────
    // factor：制度的加减(大宪章更难容忍，中央集权君主制下领主没那么敢)
    public float ForceAnger(bool breach, int temper, float factor) =>
        force_anger * (breach ? breach_factor : 1f) * (temper < 0 ? bad_factor : 1f) * factor;

    // 一位城主的心思 0～100：声势、手里的私兵占几成、哪一级、国王欠着他那一级的约、拉拢过；seed 是各人的性情，定死不变
    public static float Mind(float league, float privateShare, int estate, bool breached, bool courted, long seed)
    {
        float mind = league * 0.6f + privateShare * 45f + (Math.Abs(seed * 37L % 31L) - 15f) + (estate == Nobles ? 8f : estate == Clergy ? -12f : -4f);
        if (breached) mind += 12f;
        if (courted) mind -= 30f;
        return Math.Max(0f, Math.Min(100f, mind));
    }

    // ───── 决战与宫廷 ─────
    public float Trial(int stance, int defied) => Clamp01(trial + (stance < 0 ? trial_stubborn : 0f) + trial_defied * Math.Max(0, defied - parliament_defied));
    public long CourtCost(long income) => Math.Max(20L, (long)(income * (double)court_cost));
    public float Court(float now, bool kept) => Math.Max(0f, Math.Min(100f, now + (kept ? court_gain : -court_fade)));
    public float CourtCalm(float court) => court_calm * court / 100f;

    // ───── 两条路 ─────
    // 0 = 议会王权，100 = 绝对王权。ceded：让出去的权合计几点；node：制度的加减
    public static float Position(float power, float ceded, float sway, float node) =>
        Math.Max(0f, Math.Min(100f, 50f + (power - 50f) * 0.6f - ceded * 1.2f + sway + node));

    // 走上了就没那么容易掉头
    public static int Road(float position, int current) => position <= (current == Parliament ? 38f : 28f) ? Parliament
        : position >= (current == Absolute ? 62f : 72f) ? Absolute : Shared;

    private static float Clamp01(float value) => Math.Max(0f, Math.Min(1f, value));

    public const string FileName = "EstatesRules.json";
    private static EstatesRules _config;

    public static EstatesRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<EstatesRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][等级会议] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new EstatesRules();
        }
    }
}
