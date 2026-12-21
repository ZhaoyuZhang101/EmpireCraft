using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.GeneralSystems;

// 理念坐标(用户 2026-12-21 "直接模拟政治坐标轴……就不用一个一个理念的分开来了"，问答选"坐标为本、名字当地名"、四根轴、
// 随时代长轴、诸子百家也上坐标)：每个人、每个政党、每个政府都是四维坐标里的一个点——
//   经济(公平 ↔ 市场)、权力(民主 ↔ 威权)、传统(变革 ↔ 传统)、民族(世界 ↔ 民族)，各 -100~100。
// 理念名只是地名：落点离哪个理念的锚点最近(只看本文化已长出的轴、只认本文化已流传的理念)就叫什么；
// 没长出的轴不参与判名，也不漂移。轴随时代长出来(见 IdeologyRules.axes 的 unlock_techs)：
// 有文字才有权力、传统两根(古代叫分权 ↔ 集权、变法 ↔ 守礼)，银行业长出经济轴，工业化长出民族轴。
// 政党远近、阶层亲近照各轴的 weight 加权(权重按旧二维光谱的远近口径定，同道 ≤30、相左 ≥60、敌对 ≥90 照旧)，
// 判名用不加权的距离(和界面上的分区图一致)。
// 数值在根目录 IdeologyRules.json(见 IdeologyAxes.Game.cs 读取)；本文件只做数，不碰世界对象，单测直接编它。
public struct IdeologyPoint
{
    public float E, P, T, N;

    public IdeologyPoint(float e, float p, float t, float n)
    {
        E = e;
        P = p;
        T = t;
        N = n;
    }

    public float this[int axis]
    {
        get => axis switch { 0 => E, 1 => P, 2 => T, _ => N };
        set
        {
            switch (axis)
            {
                case 0: E = value; break;
                case 1: P = value; break;
                case 2: T = value; break;
                default: N = value; break;
            }
        }
    }

    public static IdeologyPoint From(float[] values) => values == null || values.Length < IdeologyAxes.Count
        ? default
        : new IdeologyPoint(values[0], values[1], values[2], values[3]);

    public float[] ToArray() => new[] { E, P, T, N };

    public void CopyTo(float[] target)
    {
        if (target == null || target.Length < IdeologyAxes.Count) return;
        target[0] = E;
        target[1] = P;
        target[2] = T;
        target[3] = N;
    }

    public static IdeologyPoint operator +(IdeologyPoint a, IdeologyPoint b) => new(a.E + b.E, a.P + b.P, a.T + b.T, a.N + b.N);
    public static IdeologyPoint operator -(IdeologyPoint a, IdeologyPoint b) => new(a.E - b.E, a.P - b.P, a.T - b.T, a.N - b.N);
    public static IdeologyPoint operator *(IdeologyPoint a, float k) => new(a.E * k, a.P * k, a.T * k, a.N * k);

    public IdeologyPoint Clamped()
    {
        static float C(float v) => v < -100f ? -100f : v > 100f ? 100f : v;
        return new IdeologyPoint(C(E), C(P), C(T), C(N));
    }

    // 存档用：限在 ±100 内、保留两位小数
    public IdeologyPoint Stored()
    {
        static float R(float v) => (float)Math.Round(v, 2);
        IdeologyPoint point = Clamped();
        return new IdeologyPoint(R(point.E), R(point.P), R(point.T), R(point.N));
    }

    public override string ToString() => $"({E:0},{P:0},{T:0},{N:0})";
}

public sealed class IdeologyAxisRule
{
    public string id = "";
    // 政党远近、阶层亲近里这根轴的分量(平方加权)
    public float weight = 1f;
    // 本文化有了这些科技才长出这根轴；科技系统没开的文化一开始就全有
    public List<string> unlock_techs = new();
}

public sealed class IdeologyRules
{
    // 轴的顺序固定：经济、权力、传统、民族
    public List<IdeologyAxisRule> axes = new()
    {
        new IdeologyAxisRule { id = "econ", weight = 0.9f, unlock_techs = new List<string> { "banking" } },
        new IdeologyAxisRule { id = "power", weight = 0.9f, unlock_techs = new List<string> { "writing" } },
        new IdeologyAxisRule { id = "trad", weight = 0.3f, unlock_techs = new List<string> { "writing" } },
        new IdeologyAxisRule { id = "nation", weight = 0.2f, unlock_techs = new List<string> { "industrialization" } }
    };

    // 各理念的锚点(地名所在)：经济、权力、传统、民族
    public Dictionary<string, float[]> anchors = new()
    {
        ["Anarchism"] = new[] { -80f, -85f, -70f, -60f },
        ["SocialDemocracy"] = new[] { -50f, -40f, -30f, -10f },
        ["Libertarianism"] = new[] { 20f, -80f, -20f, -30f },
        ["SocialLiberalism"] = new[] { 0f, -40f, -40f, -30f },
        ["Capitalism"] = new[] { 80f, -25f, 25f, 0f },
        ["ConservativeLiberalism"] = new[] { 50f, -30f, 30f, 10f },
        ["Centrism"] = new[] { 0f, 0f, 0f, 0f },
        ["Socialism"] = new[] { -50f, 35f, -40f, 0f },
        ["Communism"] = new[] { -85f, 75f, -70f, -40f },
        ["ReligiousDemocracy"] = new[] { 0f, 25f, 75f, 15f },
        ["Authoritarianism"] = new[] { -5f, 70f, 30f, 40f },
        ["Conservatism"] = new[] { 50f, 15f, 55f, 30f },
        ["Fascism"] = new[] { 70f, 85f, 40f, 95f },
        ["Confucianism"] = new[] { 30f, 35f, 80f, 10f },
        ["Legalism"] = new[] { 10f, 75f, -60f, 20f },
        ["HuangLao"] = new[] { -30f, -30f, 20f, 0f },
        ["Mohism"] = new[] { -60f, -10f, -40f, -20f },
        ["Agrarianism"] = new[] { -55f, 10f, 30f, 0f },
        ["Strategists"] = new[] { 25f, 60f, -20f, 40f },
        ["Diplomatists"] = new[] { 55f, -50f, -50f, -30f },
        ["YinYang"] = new[] { -35f, 55f, 60f, 0f },
        ["ImperialPower"] = new[] { 0f, 88f, 40f, 20f },
        ["GreatClans"] = new[] { 60f, 50f, 60f, 0f },
        ["ConsortKin"] = new[] { 45f, 68f, 20f, 0f },
        ["Eunuchs"] = new[] { -15f, 92f, 0f, 0f },
        ["Animism"] = new[] { -40f, 30f, 50f, 0f },
        ["RoyalKin"] = new[] { 25f, 80f, 50f, 10f },
        ["MilitaryMerit"] = new[] { 15f, 70f, 0f, 40f }
    };

    // 各阶层的天然站位(阶层利益把人往这里拉)
    public Dictionary<string, float[]> classes = new()
    {
        ["Labour"] = new[] { -70f, -20f, -30f, 0f },
        ["Peasant"] = new[] { -45f, 10f, 50f, 20f },
        ["Merchant"] = new[] { 55f, -60f, -10f, -20f },
        ["Army"] = new[] { 20f, 65f, 20f, 60f },
        ["Officer"] = new[] { 0f, 20f, 30f, 20f },
        ["Noble"] = new[] { 50f, 55f, 70f, 30f },
        ["Landlord"] = new[] { 60f, 20f, 60f, 20f },
        ["Citizen"] = new[] { 0f, -25f, -20f, 0f },
        ["Slave"] = new[] { -75f, 15f, 0f, 0f },
        ["SlaveOwner"] = new[] { 70f, 60f, 50f, 20f },
        ["Guoren"] = new[] { -20f, 20f, 30f, 20f },
        ["Yeren"] = new[] { -50f, 15f, 40f, 0f },
        ["Banner"] = new[] { 35f, 60f, 40f, 50f },
        ["Capitalist"] = new[] { 80f, -45f, 0f, 0f },
        ["Intellectual"] = new[] { -20f, -60f, -50f, -20f }
    };

    // —— 每年的漂移(见 PopulationContactMath) ——
    // 接触到一种理念，有"改信机会" × jump_share 的可能整个转过去(往它的锚点挪 jump_reach)；
    // 没转过去的也往它挪一点：比例 = 改信机会 × step_scale，至多 max_step，离得越远越听不进(超过 confidence 就不动)
    public float jump_share = 0.9f, jump_reach = 0.9f;
    public float step_scale = 3f, max_step = 0.15f, confidence = 120f;
    // 抱团：每年往自己所在地名的锚点收一点，各派才不会都磨成中间派
    public float cohesion = 0.12f;
    // 阶层利益：每年往本阶层站位挪的比例，阶层怨气满时再加 class_pull_grievance
    public float class_pull = 0.01f, class_pull_grievance = 0.02f;
    // 各人想法的随机游走(每轴标准差)；自由主义占优的城里各种主义冒头，再加 noise_pluralism
    public float noise = 1.5f, noise_pluralism = 1.5f;
    // 手上的地名在本地已不流传(古代理念进了近代……)：每年这么大比例的人按自己的落点改叫近旁流传的
    public float fade = 0.2f;
    // 判名的迟滞：新地名得比现在的近这么多才改叫(免得在两片交界来回跳)
    public float relabel_margin = 4f;
    // 指定理念(建党、入党、立宪……)时落在锚点附近的散布；子女随父母时的散布；背景人口一组里各人的散布
    public float set_jitter = 6f, inherit_jitter = 6f, background_spread = 12f;
    // 阶层亲近 = 100 - 距离 × affinity_scale
    public float affinity_scale = 0.9f;
}

public static partial class IdeologyAxes
{
    public const int Count = 4, Econ = 0, Power = 1, Trad = 2, Nation = 3, All = 15;

    private static IdeologyRules _rules;
    private static IdeologyPoint[] _anchors = Array.Empty<IdeologyPoint>();
    private static bool[] _hasAnchor = Array.Empty<bool>();
    private static IdeologyPoint[] _classes = Array.Empty<IdeologyPoint>();
    private static readonly float[] Weights = { 1f, 1f, 1f, 1f };

    public static IdeologyRules Rules
    {
        get
        {
            if (_rules == null) Apply(LoadRules());
            return _rules;
        }
    }

    // 换一套规则(读 json、单测)：把锚点、站位按枚举下标摊平，热路径不查字典
    public static void Apply(IdeologyRules rules)
    {
        rules ??= new IdeologyRules();
        var defaults = new IdeologyRules();
        Array ideologies = Enum.GetValues(typeof(PartyIdeology));
        int size = 0;
        foreach (PartyIdeology ideology in ideologies) size = Math.Max(size, (int)ideology + 1);
        var anchors = new IdeologyPoint[size];
        var has = new bool[size];
        foreach (PartyIdeology ideology in ideologies)
        {
            string key = ideology.ToString();
            float[] values = rules.anchors != null && rules.anchors.TryGetValue(key, out float[] own) && own?.Length >= Count ? own
                : defaults.anchors.TryGetValue(key, out float[] fallback) ? fallback : null;
            if (values == null) continue;
            anchors[(int)ideology] = IdeologyPoint.From(values).Clamped();
            has[(int)ideology] = true;
        }
        Array socialClasses = Enum.GetValues(typeof(SocialClass));
        int classSize = 0;
        foreach (SocialClass socialClass in socialClasses) classSize = Math.Max(classSize, (int)socialClass + 1);
        var classes = new IdeologyPoint[classSize];
        foreach (SocialClass socialClass in socialClasses)
        {
            string key = socialClass.ToString();
            float[] values = rules.classes != null && rules.classes.TryGetValue(key, out float[] own) && own?.Length >= Count ? own
                : defaults.classes.TryGetValue(key, out float[] fallback) ? fallback : null;
            if (values != null) classes[(int)socialClass] = IdeologyPoint.From(values).Clamped();
        }
        if (rules.axes == null || rules.axes.Count < Count) rules.axes = defaults.axes;
        for (int axis = 0; axis < Count; axis++) Weights[axis] = Math.Max(0f, rules.axes[axis]?.weight ?? 1f);
        _anchors = anchors;
        _hasAnchor = has;
        _classes = classes;
        _rules = rules;
    }

    public static bool HasAnchor(PartyIdeology ideology)
    {
        _ = Rules;
        int index = (int)ideology;
        return index >= 0 && index < _hasAnchor.Length && _hasAnchor[index];
    }

    public static IdeologyPoint Anchor(PartyIdeology ideology)
    {
        _ = Rules;
        int index = (int)ideology;
        return index >= 0 && index < _anchors.Length ? _anchors[index] : default;
    }

    public static IdeologyPoint ClassAnchor(SocialClass socialClass)
    {
        _ = Rules;
        int index = (int)socialClass;
        return index >= 0 && index < _classes.Length ? _classes[index] : default;
    }

    public static bool Unlocked(int mask, int axis) => (mask & (1 << axis)) != 0;

    public static int AxisCount(int mask)
    {
        int count = 0;
        for (int axis = 0; axis < Count; axis++)
            if (Unlocked(mask, axis)) count++;
        return count;
    }

    // 政党远近、阶层亲近：四根轴全算，按 weight 加权(口径同旧二维光谱)
    public static float Distance(IdeologyPoint a, IdeologyPoint b)
    {
        _ = Rules;
        float sum = 0f;
        for (int axis = 0; axis < Count; axis++)
        {
            float d = a[axis] - b[axis];
            sum += Weights[axis] * d * d;
        }
        return (float)Math.Sqrt(sum);
    }

    public static float Distance(PartyIdeology a, PartyIdeology b) => Distance(Anchor(a), Anchor(b));

    // 判名用的距离：只看已长出的轴，不加权
    public static float MapDistance(IdeologyPoint a, IdeologyPoint b, int mask)
    {
        float sum = 0f;
        for (int axis = 0; axis < Count; axis++)
        {
            if (!Unlocked(mask, axis)) continue;
            float d = a[axis] - b[axis];
            sum += d * d;
        }
        return (float)Math.Sqrt(sum);
    }

    public static float Affinity(PartyIdeology ideology, SocialClass socialClass) =>
        Affinity(Anchor(ideology), socialClass);

    public static float Affinity(IdeologyPoint point, SocialClass socialClass)
    {
        float value = 100f - Distance(point, ClassAnchor(socialClass)) * Rules.affinity_scale;
        return value < -100f ? -100f : value > 100f ? 100f : value;
    }

    // 落点在候选地名里离哪个最近；一根轴都没长出时没法分，留在原名(原名不在候选里就取第一个)
    public static PartyIdeology Nearest(IdeologyPoint point, IReadOnlyList<PartyIdeology> candidates, int mask,
        PartyIdeology fallback)
    {
        if (candidates == null || candidates.Count == 0) return fallback;
        if (AxisCount(mask) == 0)
        {
            for (int i = 0; i < candidates.Count; i++)
                if (candidates[i] == fallback) return fallback;
            return candidates[0];
        }
        PartyIdeology best = candidates[0];
        float bestDistance = float.MaxValue;
        for (int i = 0; i < candidates.Count; i++)
        {
            if (!HasAnchor(candidates[i])) continue;
            float distance = MapDistance(point, Anchor(candidates[i]), mask);
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = candidates[i];
        }
        return best;
    }

    // 一年漂移后重新判名：原名还流传、又没被别的地名明显比下去(差不到 relabel_margin)就不改
    public static PartyIdeology Relabel(IdeologyPoint point, PartyIdeology current, IReadOnlyList<PartyIdeology> candidates,
        int mask) => Relabel(point, current, candidates, mask, Rules.relabel_margin);

    public static PartyIdeology Relabel(IdeologyPoint point, PartyIdeology current, IReadOnlyList<PartyIdeology> candidates,
        int mask, float margin)
    {
        PartyIdeology nearest = Nearest(point, candidates, mask, current);
        if (nearest == current) return current;
        bool currentListed = false;
        if (candidates != null)
            for (int i = 0; i < candidates.Count; i++)
                if (candidates[i] == current)
                {
                    currentListed = true;
                    break;
                }
        if (!currentListed || !HasAnchor(current) || AxisCount(mask) == 0) return nearest;
        float stay = MapDistance(point, Anchor(current), mask);
        float move = MapDistance(point, Anchor(nearest), mask);
        return stay - move > margin ? nearest : current;
    }

    // 一组人里的某一个：在重心附近散开，但不散出本组的地名(散出去的往重心收)，不然相邻两片会自己互相漏人
    public static IdeologyPoint Member(IdeologyPoint center, float sigma, Func<float> gaussian, PartyIdeology label,
        IReadOnlyList<PartyIdeology> candidates, int mask)
    {
        IdeologyPoint point = Jitter(center, sigma, gaussian, mask);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (Nearest(point, candidates, mask, label) == label) return point;
            point = center + (point - center) * 0.5f;
        }
        return center;
    }

    // 换了地名：还没长出的轴照新地名的锚点放。不然留着旧地名的值，等那根轴长出来，这些人会一下子全改名
    public static IdeologyPoint Settle(IdeologyPoint point, PartyIdeology label, int mask)
    {
        if (!HasAnchor(label)) return point;
        IdeologyPoint anchor = Anchor(label);
        for (int axis = 0; axis < Count; axis++)
            if (!Unlocked(mask, axis)) point[axis] = anchor[axis];
        return point;
    }

    // 往 target 挪 fraction(0~1)；没长出的轴不动
    public static IdeologyPoint Toward(IdeologyPoint point, IdeologyPoint target, float fraction, int mask)
    {
        if (fraction <= 0f) return point;
        if (fraction > 1f) fraction = 1f;
        for (int axis = 0; axis < Count; axis++)
            if (Unlocked(mask, axis)) point[axis] += (target[axis] - point[axis]) * fraction;
        return point;
    }

    // 各轴加一点高斯扰动；gaussian 返回标准正态数(主线程用 Unity 随机数、工作线程用自己的随机数)
    public static IdeologyPoint Jitter(IdeologyPoint point, float sigma, Func<float> gaussian, int mask = All)
    {
        if (sigma <= 0f || gaussian == null) return point;
        for (int axis = 0; axis < Count; axis++)
            if (Unlocked(mask, axis)) point[axis] += gaussian() * sigma;
        return point.Clamped();
    }

    // 锚点附近照编号定下的一个落点：同一个人每次算都一样
    public static IdeologyPoint Steady(PartyIdeology ideology, long id)
    {
        ulong seed = unchecked((ulong)id * 0x9E3779B97F4A7C15UL) ^ 0xD1B54A32D192ED03UL;
        float Next()
        {
            seed ^= seed >> 12;
            seed ^= seed << 25;
            seed ^= seed >> 27;
            return (float)((unchecked(seed * 0x2545F4914F6CDD1DUL) >> 40) / 16777216.0);
        }
        return Jitter(Anchor(ideology), Rules.set_jitter, () => Gaussian(1f - Next(), Next()));
    }

    // 标准正态数(Box-Muller)：u1、u2 是 (0,1] 的均匀数
    public static float Gaussian(float u1, float u2)
    {
        if (u1 < 1e-6f) u1 = 1e-6f;
        return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
    }

    // 两团人合到一起后的落点(按人数加权)
    public static IdeologyPoint Blend(IdeologyPoint a, float weightA, IdeologyPoint b, float weightB)
    {
        float total = weightA + weightB;
        if (total <= 0f) return a;
        return a * (weightA / total) + b * (weightB / total);
    }
}
