using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 阶级的分量与动作(用户 2026-12-21 "阶级存在感真的很低"，选"三步都做"；又定：弱阶级起不了事、只能跟在强阶级后面；
// 科技与制度本身就改变阶级强弱，"时代的浪潮势不可挡"；让步要动别人的利益，被动的阶级"是不会同意的")：
//   · 势力：人数、田产、钱财、官职、兵权五样各折份额再加权，工业化越深越看钱财；
//   · 时代：科技的利弊、施行的制度、一波波"时代潮"合成一个推力，势力逐年向它靠，压制只能拖慢；
//     每一波都有兴起的、失势的、人多了却吃苦的(没有相应的制度就一直苦)；
//   · 压制：谁压着谁、压多重，看压人的有多强、自己满不满意，另加驻军；
//   · 带头：自己的势力过线、挣得开头上的压制才带得了头；别的阶级只能入伙添力；
//   · 让步：求的一方有多大的力，对拦的一方有多大的力，拦得住就办不成。
// 数值在根目录 ClassRules.json；算法只认数，不碰世界对象(取数见 ClassPowerSystem，动作见 ClassMovementSystem)
public sealed class ClassAssets
{
    // 人均持有(人数那一样人人一份)；田产是把佃出去的地按这个分
    public float land, money, office, arms;
}

public sealed class ClassWeights
{
    public float people = 1f, land, money, office, arms;
}

public sealed class ClassTide
{
    public string id = "", driver = "";
    // 要的科技(各占几成)；让位给后来的潮(后来的走满时自己退掉几成)
    public Dictionary<string, float> techs = new(), yields_to = new();
    // 兴起、失势(势力的对数)；吃苦的(怨气)；人数添几成
    public Dictionary<SocialClass, float> rise = new(), fall = new(), burden = new(), people = new();
}

public sealed class ClassAct
{
    public string id = "", effect = "";
    public SocialClass[] classes = Array.Empty<SocialClass>();
    public float most;
}

public sealed class ClassRules
{
    public ClassWeights weights_agrarian = new(), weights_industrial = new();
    // 自耕农再多，也总有这么一份田在大户手里
    public float estate_share = 0.25f;
    public Dictionary<SocialClass, ClassAssets> hold = new();
    // 工业走满时的持有(没写的阶级照旧)：钱和朝里的门路向资本家集中，官职不再只归官僚
    public Dictionary<SocialClass, ClassAssets> hold_industrial = new();
    // 产业归公的几成[私有, 混合, 国有]：归公的那份家当从资本家转到管它的官僚手里
    public float[] state_owned = { 0f, 0.2f, 0.9f };
    // 没有明写利害的阶级照近亲推(资本家照商人、旗人照贵族与军人……)
    public Dictionary<SocialClass, Dictionary<SocialClass, float>> derived = new();

    public float tech_sway = 0.3f, tech_scale = 8f, institution_sway = 0.45f, institution_scale = 8f, sway_most = 1.3f;
    public float tide_pace = 0.08f, tide_brake = 0.6f, fortune_fade = 0.06f;
    public List<ClassTide> tides = new();
    public float relief_need = 1.6f, relief_half_life = 60f, labour_law_relief = 0.2f, wage_relief = 0.08f, welfare_relief = 0.12f;

    public float strong_power = 0.15f, lag_grievance = 24f, lag_need = 0.35f, decline_grievance = 14f, elite_strain = 18f;
    public HashSet<SocialClass> elites = new();
    public float elite_peak = 0.6f, claim_grievance = 0.35f;
    public float affinity_heat = 40f, favor_heat = 30f;

    public Dictionary<SocialClass, Dictionary<SocialClass, float>> press = new();
    public float press_slack = 0.8f, guard_press = 0.9f, guard_full = 25f, loose_hold = 0.06f;
    public float organised_floor = 0.25f, lead_power = 0.1f, lead_ratio = 0.7f, rebel_ratio = 1f, follow_share = 0.7f, local_ratio = 0.45f;
    public HashSet<SocialClass> never_lead = new();
    public float join_grievance = 45f, bond_need = 0.5f, bond_base = 0.3f, bond_cause = 0.25f, bond_foe = 0.35f, bond_crisis = 0.25f, bond_press = 0.8f;

    // 庶民闹起来、消停下去的怨气线；大户手里有办法，一点不如意就使出来
    public float act_grievance = 40f, calm_grievance = 30f, elite_act_grievance = 22f, elite_calm_grievance = 14f, heat_pace = 0.25f, stale_threshold = 60f, stale_mobilise = 1.5f;
    public int stale_years = 8, answer_wait_years = 2;
    public List<ClassAct> acts = new();
    public float tax_most = 0.45f, levy_most = 0.45f, relief_reserve = 3f;
    public float push_years = 0.08f, push_fear = 0.05f, push_ally = 0.5f, veto_scale = 0.1f, commoner_veto = 0.2f;
    // 替人办事的(官、兵)：论谁当家时打几折[平时, 工业时代]。古时官僚自成一家，工业时代多半是替别人掌印
    public Dictionary<SocialClass, float[]> servants = new();
    // 一伙至多几个阶级跟着
    public int most_allies = 3;
    public Dictionary<string, float> ruler_push = new(), ruler_guard = new();
    // 动人根本利益、被动的阶级拦得住就提不上朝的诉求(TemporaryFactionType 的名字)
    public HashSet<string> veto_claims = new();
    public float win_fortune = 0.5f, win_foe_fortune = -0.4f, lose_fortune = -0.35f;

    public static readonly SocialClass[] All = (SocialClass[])Enum.GetValues(typeof(SocialClass));

    private static float Clamp(float value, float low, float high) => Math.Max(low, Math.Min(high, value));
    private static float Clamp01(float value) => Clamp(value, 0f, 1f);
    private static float Lerp(float from, float to, float t) => from + (to - from) * Clamp01(t);
    public static float Get(Dictionary<SocialClass, float> map, SocialClass social) => map != null && map.TryGetValue(social, out float value) ? value : 0f;

    // 种地的庶民(与 ClassSystem.IsPeasantry 同)
    public static bool Tills(SocialClass social) => social is SocialClass.Peasant or SocialClass.Guoren or SocialClass.Yeren;

    #region 势力

    // 五样家底折成势力份额(合计 1)。people 人口份额，landless 无地的几成，industry 工业化 0~1，sway 时代与得失(对数)，owned 产业归公几成
    public Dictionary<SocialClass, float> Power(Dictionary<SocialClass, float> people, float landless, float industry, Dictionary<SocialClass, float> sway, float owned = 0f)
    {
        var power = new Dictionary<SocialClass, float>();
        foreach (SocialClass social in All) power[social] = 0f;
        float head = people?.Values.Sum() ?? 0f;
        if (head <= 0f) return power;
        if (hold.Count == 0)
        {
            foreach (SocialClass social in All) power[social] = Get(people, social) / head;
            return power;
        }
        foreach ((string _, float weight, Func<SocialClass, float> stake) in Stakes(people, landless, industry, owned))
        {
            float total = All.Sum(stake);
            if (total <= 0f || weight <= 0f) continue;
            foreach (SocialClass social in All) power[social] += weight * stake(social) / total;
        }
        float sum = 0f;
        foreach (SocialClass social in All)
        {
            power[social] *= (float)Math.Exp(Clamp(Get(sway, social), -2f, 2f));
            sum += power[social];
        }
        if (sum > 0f)
            foreach (SocialClass social in All) power[social] /= sum;
        return power;
    }

    // 五样家底：哪一样、占多重、各阶级各有多少。田拆成两份：自耕农守得住的一份归种地的，其余按各家占田分
    private IEnumerable<(string asset, float weight, Func<SocialClass, float> stake)> Stakes(Dictionary<SocialClass, float> people, float landless, float industry, float owned)
    {
        float Hold(SocialClass social, Func<ClassAssets, float> pick)
        {
            float had = hold.TryGetValue(social, out ClassAssets assets) ? pick(assets) : 0f;
            return hold_industrial.TryGetValue(social, out ClassAssets later) ? Lerp(had, pick(later), industry) : had;
        }
        float Stake(SocialClass social, Func<ClassAssets, float> pick) =>
            Get(people, social) * Hold(social, pick) * (social == SocialClass.Capitalist ? 1f - Clamp01(owned) : 1f);
        float Public(SocialClass social) => social != SocialClass.Officer ? 0f
            : Clamp01(owned) * Get(people, SocialClass.Capitalist) * Hold(SocialClass.Capitalist, a => a.money);
        float Weight(Func<ClassWeights, float> pick) => Lerp(pick(weights_agrarian), pick(weights_industrial), industry);
        float tillers = All.Where(Tills).Sum(social => Get(people, social));
        float own = tillers > 0f ? (1f - Clamp01(landless)) * (1f - estate_share) : 0f;
        float land = Weight(w => w.land);
        yield return ("people", Weight(w => w.people), social => Get(people, social));
        yield return ("land", land * own, social => Tills(social) ? Get(people, social) : 0f);
        yield return ("land", land * (1f - own), social => Stake(social, a => a.land));
        yield return ("money", Weight(w => w.money), social => Stake(social, a => a.money) + Public(social));
        yield return ("office", Weight(w => w.office), social => Stake(social, a => a.office));
        yield return ("arms", Weight(w => w.arms), social => Stake(social, a => a.arms));
    }

    // 这个阶级各样家底占全国几成(界面看"凭什么强")：人、田、钱、官、兵
    public Dictionary<string, float> Estates(SocialClass social, Dictionary<SocialClass, float> people, float landless, float industry, float owned = 0f)
    {
        var own = new Dictionary<string, float>();
        var all = new Dictionary<string, float>();
        foreach ((string asset, float weight, Func<SocialClass, float> stake) in Stakes(people, landless, industry, owned))
        {
            float total = All.Sum(stake);
            own.TryGetValue(asset, out float had);
            all.TryGetValue(asset, out float sum);
            own[asset] = had + (total > 0f ? weight * stake(social) / total : 0f);
            all[asset] = sum + (total > 0f ? weight : 0f);
        }
        return own.ToDictionary(pair => pair.Key, pair => all[pair.Key] > 0f ? pair.Value / all[pair.Key] : 0f);
    }

    // 没有明写利害的阶级照近亲推；明写过的(哪怕是反面)不动
    public float Derive(Dictionary<SocialClass, float> effects, SocialClass social)
    {
        if (effects == null || effects.Count == 0) return 0f;
        if (effects.TryGetValue(social, out float value)) return value;
        return derived.TryGetValue(social, out Dictionary<SocialClass, float> kin) ? kin.Sum(pair => pair.Value * Get(effects, pair.Key)) : 0f;
    }

    // 一派对一个阶级的号召力：先天定位与近来的好感
    public double Appeal(float affinity, float favor) => Math.Exp(affinity / Math.Max(1f, affinity_heat) + (favor - 50f) / Math.Max(1f, favor_heat));

    #endregion

    #region 时代

    // 各波时代潮走到几成：科技掌握几成 × 国情到几成，再让位给后来的
    public Dictionary<string, float> Tides(Func<string, bool> knows, Func<string, float> driver)
    {
        var raw = new Dictionary<string, float>();
        foreach (ClassTide tide in tides)
        {
            float total = tide.techs.Values.Sum();
            float known = total > 0f ? tide.techs.Where(pair => knows(pair.Key)).Sum(pair => pair.Value) / total : 1f;
            raw[tide.id] = known <= 0f ? 0f : Clamp01(known * driver(tide.driver));
        }
        var result = new Dictionary<string, float>();
        foreach (ClassTide tide in tides)
        {
            float value = raw[tide.id];
            foreach (KeyValuePair<string, float> later in tide.yields_to)
                if (raw.TryGetValue(later.Key, out float next)) value *= 1f - Clamp01(later.Value) * next;
            result[tide.id] = value;
        }
        return result;
    }

    // 时代给的势(对数)：科技的利弊、施行的制度各自有个头，加上各波时代潮
    public float Sway(SocialClass social, float techs, float institutions, Dictionary<string, float> progress)
    {
        float value = tech_sway * (float)Math.Tanh(techs / Math.Max(0.1f, tech_scale)) +
                      institution_sway * (float)Math.Tanh(institutions / Math.Max(0.1f, institution_scale));
        foreach (ClassTide tide in tides)
            if (progress.TryGetValue(tide.id, out float at)) value += at * (Get(tide.rise, social) - Get(tide.fall, social));
        return Clamp(value, -sway_most, sway_most);
    }

    // 一年走多少：往上走的被头上的压制拖慢，拖不停；失势的没人替他拖
    public float Drift(float current, float target, float held, float years)
    {
        float pace = tide_pace * (target > current ? 1f - tide_brake * Clamp01(held) : 1f);
        return current + (target - current) * (1f - (float)Math.Pow(1f - Clamp01(pace), Math.Max(0f, years)));
    }

    // 吃苦的一方添多少怨气，苦在哪一波。工业那一波走到一半最苦(没有别的出路)，走满了减半
    public (float value, string tide) Burden(SocialClass social, Dictionary<string, float> progress, float relief)
    {
        float sum = 0f, top = 0f;
        string cause = "";
        foreach (ClassTide tide in tides)
        {
            float weight = Get(tide.burden, social);
            if (weight <= 0f || !progress.TryGetValue(tide.id, out float at) || at <= 0f) continue;
            float value = weight * (tide.id == "industry" ? Hardship(at) : at) * (1f - Clamp01(relief));
            sum += value;
            if (value <= top) continue;
            top = value;
            cause = tide.id;
        }
        return (sum, cause);
    }

    public static float Hardship(float at) => at <= 0.5f ? Clamp01(at * 2f) : 1f - (Clamp01(at) - 0.5f);

    // 替他说话的制度抵掉几成苦：新立的最管用，年久就走样
    public float Relief(IEnumerable<(float weight, float years)> supports) =>
        Clamp01(supports.Sum(item => item.weight * (float)Math.Pow(0.5d, item.years / Math.Max(1f, relief_half_life))) / Math.Max(0.1f, relief_need));

    public float LabourRelief(int law, int wage, int welfare) => law * labour_law_relief + wage * wage_relief + welfare * welfare_relief;

    // 势力大了、朝中却没人替他说话(regard 朝廷向着他几分，-1~1)：只有改制、换人执政能化解
    public float Lag(float power, float sway, float regard) =>
        lag_grievance * Clamp01(power / strong_power) * Clamp01(sway / 0.5f) * Clamp01((lag_need - regard) / (lag_need + 0.5f));

    // 眼看着失势的
    public float Decline(float power, float sway) => decline_grievance * Clamp01(power / strong_power) * Clamp01(-sway / 0.6f);

    public float Strain(SocialClass social, float crisis) => elites.Contains(social) ? elite_strain * Clamp01(crisis) : 0f;

    // 全国最高的怨气(别处拿它当民怨用)：大户的怨气打折，免得地主发牢骚也算民变
    public float Peak(IEnumerable<KeyValuePair<SocialClass, float>> grievances)
    {
        float top = 0f;
        if (grievances == null) return top;
        foreach (KeyValuePair<SocialClass, float> pair in grievances)
            top = Math.Max(top, elites.Contains(pair.Key) ? pair.Value * elite_peak : pair.Value);
        return top;
    }

    #endregion

    #region 压制、带头、联合

    public float PressOf(SocialClass presser, SocialClass pressed) =>
        press.TryGetValue(pressed, out Dictionary<SocialClass, float> map) ? Get(map, presser) : 0f;

    // 头上的压制：压人的有多强、自己满不满意(自己也一肚子气就松手)，另加听话的驻军。except 里的已入伙，不再压人
    public float Held(SocialClass social, Dictionary<SocialClass, float> power, Dictionary<SocialClass, float> grievances, float suppression,
        ICollection<SocialClass> except = null)
    {
        float sum = 0f;
        if (press.TryGetValue(social, out Dictionary<SocialClass, float> map))
            foreach (KeyValuePair<SocialClass, float> pair in map)
                if (except == null || !except.Contains(pair.Key))
                    sum += pair.Value * Get(power, pair.Key) * (1f - press_slack * Clamp01(Get(grievances, pair.Key) / 100f));
        if (social != SocialClass.Army && (except == null || !except.Contains(SocialClass.Army)))
            sum += guard_press * Get(power, SocialClass.Army) * (1f - Clamp01(Get(grievances, SocialClass.Army) / 100f)) *
                   Clamp01((5f + Math.Max(0f, suppression)) / Math.Max(1f, guard_full));
        return Math.Max(loose_hold, sum);
    }

    // 使得出来的力：势力 × 组织起来几成
    public float Strength(float power, float mobilization) => power * (organised_floor + (1f - organised_floor) * Clamp01(mobilization / 100f));

    // 带不带得了头：自己够强，也挣得开头上的压制。靠别人撑腰不算
    public bool Leads(SocialClass social, float power, float strength, float held) =>
        !never_lead.Contains(social) && power >= lead_power && strength >= held * lead_ratio;

    // 两个阶级凑不凑得到一处(0 以下是死对头)
    public float Bond(SocialClass one, SocialClass other, Dictionary<SocialClass, float> power, bool sameCause, float crisis)
    {
        float foes = 0f;
        foreach (SocialClass foe in All)
            foes += Math.Min(PressOf(foe, one), PressOf(foe, other)) * Get(power, foe);
        return bond_base + (sameCause ? bond_cause : 0f) + bond_foe * Clamp01(foes / 0.12f) + bond_crisis * Clamp01(crisis) -
               bond_press * (PressOf(one, other) + PressOf(other, one));
    }

    // 一伙人对头上压制的倍数：带头的全力，入伙的打折
    public float Odds(SocialClass leader, ICollection<SocialClass> allies, Dictionary<SocialClass, float> power,
        Dictionary<SocialClass, float> grievances, Dictionary<SocialClass, float> mobilization, float suppression)
    {
        float force = Strength(Get(power, leader), Get(mobilization, leader));
        if (allies != null)
            foreach (SocialClass ally in allies)
                if (ally != leader) force += follow_share * Strength(Get(power, ally), Get(mobilization, ally));
        return force / Held(leader, power, grievances, suppression, allies);
    }

    #endregion

    #region 动作与让步

    public ClassAct ActOf(SocialClass social) => acts.FirstOrDefault(act => act.classes != null && act.classes.Contains(social));

    public float ActAt(SocialClass social) => elites.Contains(social) ? elite_act_grievance : act_grievance;

    public float CalmAt(SocialClass social) => elites.Contains(social) ? elite_calm_grievance : calm_grievance;

    public float Heat(SocialClass social, float heat, float grievance, float years) =>
        Clamp01(heat + (Clamp01((grievance - CalmAt(social)) / 45f) - heat) * (1f - (float)Math.Pow(1f - Clamp01(heat_pace), Math.Max(0f, years))));

    // 闹起来的分量：势力越大、闹得越久越重
    public float Bite(ClassAct act, float power, float heat, float years) => act == null ? 0f :
        act.most * Clamp01(heat) * (float)Math.Sqrt(Clamp01(power / strong_power)) * Math.Min(1.4f, 1f + 0.05f * Math.Max(0f, years));

    // 起事的怨气线：久拖不理的低一些
    public float RiseAt(float threshold, int years) => years >= stale_years ? Math.Min(threshold, stale_threshold) : threshold;

    // 求的一方有多大的力：自己的势力与怨气、拖了几年、入伙的帮腔、怕他真反
    public float Push(float power, float grievance, int years, float mobilization, float allied, string ruler) =>
        (power * Clamp01(grievance / 100f) * (1f + push_years * Math.Max(0, years)) + push_ally * allied + push_fear * Clamp01(mobilization / 100f)) *
        (ruler != null && ruler_push.TryGetValue(ruler, out float factor) ? factor : 1f);

    // 朝里说不说得上话：庶民在普选、群众政治来到以前拦不住朝廷，只有两成；随大众时代那一波涨到十成
    public float VetoVoice(bool commoner, float masses) => commoner ? commoner_veto + (1f - commoner_veto) * Clamp01(masses) : 1f;

    // 谁当家：势力 × 朝中有没有人 × 说不说得上话，不只看人多势众。产业归公的国家，官僚是替自己掌印；军阀(martial)手下的兵替自己打仗
    public SocialClass? Ruling(Dictionary<SocialClass, float> power, Dictionary<SocialClass, float> regard, float industry, float masses,
        Func<SocialClass, bool> commoner, float owned = 0f, bool martial = false)
    {
        SocialClass? best = null;
        float top = 0f;
        foreach (KeyValuePair<SocialClass, float> pair in power)
        {
            float value = pair.Value * (0.5f + 0.5f * Clamp(Get(regard, pair.Key), -0.6f, 1f)) * VetoVoice(commoner(pair.Key), masses);
            if (martial && pair.Key == SocialClass.Army) value *= 1.5f;
            else if (servants.TryGetValue(pair.Key, out float[] fade) && fade.Length == 2) value *= fade[0] + (fade[1] - fade[0]) * Clamp01(industry) * (1f - Clamp01(owned));
            if (value <= top) continue;
            top = value;
            best = pair.Key;
        }
        return best;
    }

    // 拦的一方：伤他多重 × 势力 × 朝中有没有人替他说话。返回合计与拦得最凶的
    public (float value, SocialClass? who) Veto(Dictionary<SocialClass, float> harms, Dictionary<SocialClass, float> power, Dictionary<SocialClass, float> regard)
    {
        float sum = 0f, top = 0f;
        SocialClass? who = null;
        foreach (KeyValuePair<SocialClass, float> pair in harms)
        {
            if (pair.Value <= 0f) continue;
            float value = pair.Value * veto_scale * Get(power, pair.Key) * (0.5f + 0.5f * Clamp(Get(regard, pair.Key), -0.6f, 1f));
            sum += value;
            if (value <= top) continue;
            top = value;
            who = pair.Key;
        }
        return (sum, who);
    }

    #endregion

    public const string FileName = "ClassRules.json";
    private static ClassRules _config;

    public static ClassRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<ClassRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][阶级] {FileName} 读取失败，势力只按人口算：{exception.Message}");
            }
            return _config ??= new ClassRules();
        }
    }
}
