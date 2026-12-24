using System;
using System.Collections.Generic;
using System.Linq;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一群人：有实体的一人一条，背景人口一组一条(Group 为真：组里各人在重心附近散开，散布同每年的漂移)
public readonly struct IdeologyCrowd
{
    public readonly SocialClass Class;
    public readonly PartyIdeology Label;
    public readonly IdeologyPoint Point;
    public readonly float Weight;
    public readonly bool Group;

    public IdeologyCrowd(SocialClass socialClass, PartyIdeology label, IdeologyPoint point, float weight, bool group)
    {
        Class = socialClass;
        Label = label;
        Point = point;
        Weight = weight;
        Group = group;
    }
}

// 一国民心落在坐标上的什么地方(总览「理念」页，见 IdeologyClimate.Of、UI/Shell/Pages/IdeologyBoard)：
// 重心、各地名几成、散得多开、哪两派隔得最远，另抽一批样本给坐标图画点、给单轴条画疏密。
// 抽样照编号定死，同一批人每次画出来都一样。只做数，不碰世界对象，单测直接编它。
public sealed class IdeologySurvey
{
    public const int Bins = 40;
    private const int Samples = 2400, DotEvery = 3;
    // 分化看各人离重心平均多远(折到每根轴)：低于 Close 是低，高于 Apart 是高
    public const float Close = 17f, Apart = 28f;
    // 两派都占到这么多才算得上一派
    private const float CampShare = 0.08f;

    public int Mask { get; private set; }
    // 多半的人信的还是古代学说：权力、传统两根轴用古代叫法
    public bool Ancient { get; private set; }
    public IReadOnlyList<PartyIdeology> Places { get; private set; } = Array.Empty<PartyIdeology>();
    public float Total { get; private set; }
    public IdeologyPoint Mean { get; private set; }
    // 各人离重心的平均远近，折到每根轴
    public float Spread { get; private set; }
    // 地名 → 占几成
    public readonly Dictionary<PartyIdeology, float> Shares = new();
    // 地名 → 哪些阶层格外多(至多两个)
    public readonly Dictionary<PartyIdeology, List<SocialClass>> Crowded = new();
    public readonly Dictionary<SocialClass, float> Classes = new();
    // 每根轴分 Bins 段：各段样本数、那一段里最多的地名
    public readonly int[][] Counts = new int[IdeologyAxes.Count][];
    public readonly PartyIdeology[][] Tones = new PartyIdeology[IdeologyAxes.Count][];
    public readonly List<(IdeologyPoint point, PartyIdeology label)> Dots = new();

    public bool Empty => Total <= 0f;
    public float Share(PartyIdeology ideology) => Shares.TryGetValue(ideology, out float share) ? share : 0f;
    public PartyIdeology Leading => Shares.Count == 0 ? PartyIdeology.Centrism : Shares.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).First().Key;
    // 0 低、1 中、2 高
    public int Division => Spread < Close ? 0 : Spread > Apart ? 2 : 1;

    public static IdeologySurvey Of(IReadOnlyList<IdeologyCrowd> crowd, IReadOnlyList<PartyIdeology> places, int mask, bool sample = true)
    {
        var survey = new IdeologySurvey { Mask = mask, Places = places ?? Array.Empty<PartyIdeology>() };
        survey.Count(crowd);
        survey.Ancient = survey.Empty ? survey.Places.Count > 0 && survey.Places.All(IdeologyFamilies.IsAncient)
            : survey.Shares.Where(pair => IdeologyFamilies.IsAncient(pair.Key)).Sum(pair => pair.Value) > 0.5f;
        if (sample && !survey.Empty) survey.Sample(crowd);
        return survey;
    }

    private void Count(IReadOnlyList<IdeologyCrowd> crowd)
    {
        var sum = new double[IdeologyAxes.Count];
        double total = 0d;
        var labels = new Dictionary<PartyIdeology, double>();
        var classes = new Dictionary<SocialClass, double>();
        var pairs = new Dictionary<(PartyIdeology, SocialClass), double>();
        foreach (IdeologyCrowd item in crowd)
        {
            if (item.Weight <= 0f) continue;
            total += item.Weight;
            for (int axis = 0; axis < IdeologyAxes.Count; axis++) sum[axis] += item.Point[axis] * item.Weight;
            labels[item.Label] = (labels.TryGetValue(item.Label, out double here) ? here : 0d) + item.Weight;
            classes[item.Class] = (classes.TryGetValue(item.Class, out double own) ? own : 0d) + item.Weight;
            pairs[(item.Label, item.Class)] = (pairs.TryGetValue((item.Label, item.Class), out double both) ? both : 0d) + item.Weight;
        }
        if (total <= 0d) return;
        Total = (float)total;
        var mean = new IdeologyPoint();
        for (int axis = 0; axis < IdeologyAxes.Count; axis++) mean[axis] = (float)(sum[axis] / total);
        Mean = mean;
        foreach (KeyValuePair<PartyIdeology, double> pair in labels) Shares[pair.Key] = (float)(pair.Value / total);
        foreach (KeyValuePair<SocialClass, double> pair in classes) Classes[pair.Key] = (float)(pair.Value / total);
        // 格外多：在这一片里至少占一成，且比在全国的占比高出一成以上
        foreach (KeyValuePair<PartyIdeology, double> pair in labels)
            Crowded[pair.Key] = Classes.Select(item => (item.Key, inside: (float)(pairs.TryGetValue((pair.Key, item.Key), out double both) ? both / pair.Value : 0d), item.Value))
                .Where(item => item.inside >= 0.1f && item.inside > item.Value * 1.1f).OrderByDescending(item => item.inside / item.Value).Take(2)
                .Select(item => item.Key).ToList();
    }

    private void Sample(IReadOnlyList<IdeologyCrowd> crowd)
    {
        var tally = new Dictionary<PartyIdeology, int>[IdeologyAxes.Count, Bins];
        for (int axis = 0; axis < IdeologyAxes.Count; axis++)
        {
            Counts[axis] = new int[Bins];
            Tones[axis] = new PartyIdeology[Bins];
        }
        ulong seed = 0x9E3779B97F4A7C15UL;
        float Next()
        {
            seed ^= seed >> 12;
            seed ^= seed << 25;
            seed ^= seed >> 27;
            return (float)((unchecked(seed * 0x2545F4914F6CDD1DUL) >> 40) / 16777216.0);
        }
        float Gauss() => IdeologyAxes.Gaussian(1f - Next(), Next());
        float spread = IdeologyAxes.Rules.background_spread, step = Total / Samples;
        // 散到别家地界上的重新撒：Member 往中心收，重心挨着边界的一组会在边界上堆成一条
        IdeologyPoint Place(IdeologyCrowd item)
        {
            if (!Places.Contains(item.Label)) return IdeologyAxes.Jitter(item.Point, spread, Gauss, Mask);
            for (int attempt = 0; attempt < 6; attempt++)
            {
                IdeologyPoint point = IdeologyAxes.Jitter(item.Point, spread, Gauss, Mask);
                if (IdeologyAxes.Nearest(point, Places, Mask, item.Label) == item.Label) return point;
            }
            return IdeologyAxes.Member(item.Point, spread, Gauss, item.Label, Places, Mask);
        }
        double seen = 0d, distance = 0d;
        int drawn = 0;
        foreach (IdeologyCrowd item in crowd)
        {
            if (item.Weight <= 0f) continue;
            seen += item.Weight;
            while (drawn < Samples && seen >= (drawn + 0.5d) * step)
            {
                IdeologyPoint point = item.Group ? Place(item) : item.Point;
                if (drawn % DotEvery == 0) Dots.Add((point, item.Label));
                distance += IdeologyAxes.MapDistance(point, Mean, Mask);
                for (int axis = 0; axis < IdeologyAxes.Count; axis++)
                {
                    int bin = Math.Max(0, Math.Min(Bins - 1, (int)((point[axis] + 100f) / 200f * Bins)));
                    Counts[axis][bin]++;
                    Dictionary<PartyIdeology, int> here = tally[axis, bin] ??= new Dictionary<PartyIdeology, int>();
                    here[item.Label] = (here.TryGetValue(item.Label, out int count) ? count : 0) + 1;
                }
                drawn++;
            }
        }
        for (int axis = 0; axis < IdeologyAxes.Count; axis++)
            for (int bin = 0; bin < Bins; bin++)
                Tones[axis][bin] = tally[axis, bin] == null ? PartyIdeology.Centrism
                    : tally[axis, bin].OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).First().Key;
        if (drawn > 0) Spread = (float)(distance / drawn / Math.Sqrt(Math.Max(1, IdeologyAxes.AxisCount(Mask))));
    }

    // 某根轴上负端、居中、正端各几成(±margin 以内算居中)
    public (float low, float middle, float high) Sides(int axis, float margin = 20f)
    {
        int low = 0, high = 0, all = 0;
        for (int bin = 0; bin < Bins; bin++)
        {
            float at = -100f + 200f * (bin + 0.5f) / Bins;
            int count = Counts[axis]?[bin] ?? 0;
            all += count;
            if (at < -margin) low += count;
            else if (at > margin) high += count;
        }
        return all == 0 ? (0f, 0f, 0f) : (low / (float)all, (all - low - high) / (float)all, high / (float)all);
    }

    // 争得最厉害的两派：人都不少、又隔得远。没有就是空
    public (PartyIdeology a, PartyIdeology b)? Camps()
    {
        List<PartyIdeology> large = Shares.Where(pair => pair.Value >= CampShare && IdeologyAxes.HasAnchor(pair.Key)).OrderByDescending(pair => pair.Value)
            .Select(pair => pair.Key).ToList();
        (PartyIdeology, PartyIdeology)? best = null;
        float most = 0f;
        for (int i = 0; i < large.Count; i++)
            for (int j = i + 1; j < large.Count; j++)
            {
                float apart = IdeologyAxes.MapDistance(IdeologyAxes.Anchor(large[i]), IdeologyAxes.Anchor(large[j]), Mask);
                float value = Share(large[i]) * Share(large[j]) * apart * apart;
                if (value <= most) continue;
                most = value;
                best = (large[i], large[j]);
            }
        return best;
    }

    // 从旧重心到现在，走得最远的那根轴；都不到 least 分是没动
    public (int axis, float change)? Drift(IdeologyPoint from, float least = 2f)
    {
        int best = -1;
        for (int axis = 0; axis < IdeologyAxes.Count; axis++)
            if (IdeologyAxes.Unlocked(Mask, axis) && (best < 0 || Math.Abs(Mean[axis] - from[axis]) > Math.Abs(Mean[best] - from[best]))) best = axis;
        return best < 0 || Math.Abs(Mean[best] - from[best]) < least ? null : (best, Mean[best] - from[best]);
    }
}

// 眼下把民心往哪边拉的几股劲
public enum IdeologyPullKind { Prosperity, Industry, Landless, Settled, Foreign, Class, School, Orthodox, Book, Mood }

public readonly struct IdeologyPull
{
    public readonly IdeologyPullKind Kind;
    // 外来、学校、独尊、著作说的是哪一种理念；阶层利益说的是哪个阶层
    public readonly PartyIdeology? Ideology;
    public readonly SocialClass Class;
    // 时局说的是哪一种(IdeologyRules.moods 的键)
    public readonly string Mood;
    public readonly int Axis;
    public readonly bool Positive;
    // 一年大约把全国重心往那一端挪几分
    public readonly float Strength;

    public IdeologyPull(IdeologyPullKind kind, PartyIdeology? ideology, SocialClass socialClass, int axis, bool positive, float strength, string mood = "")
    {
        Kind = kind;
        Ideology = ideology;
        Class = socialClass;
        Axis = axis;
        Positive = positive;
        Strength = strength;
        Mood = mood;
    }
}

// 各股劲的大小：都是每年漂移(PopulationContactMath)、国民教育、藏书真用的数，按全国人口平均
public sealed class IdeologyForces
{
    public float Prosperity, Industry, Landless, Settled, Decay;
    public readonly Dictionary<SocialClass, float> Grievances = new();
    public PartyIdeology? Foreign, School, Orthodox;
    public float ForeignPressure, External = 1f, SchoolPush, SchoolUntil;
    // 理念 → 今年藏书说服的强度(各城按人口平均)
    public readonly Dictionary<PartyIdeology, float> Books = new();
    public IdeologyMood[] Moods = Array.Empty<IdeologyMood>();

    // 比这还小的不列
    private const float Least = 0.02f;
    // 每年漂移里各种际遇占的份(见 PopulationContactMath.Decide)：兴旺、工业、失地各两成，自耕农一成半，外来思潮不到一成
    private const float TownShare = 0.2f, FarmShare = 0.15f, ForeignShare = 0.09f, LocalShare = 0.7f, OrthodoxGain = 0.8f;
    private const float MeetChance = 0.0125f;

    // 碰上一回，平均往那边挪几成：少数人干脆改信，多数人只挪一小步，隔得越远越听不进去(trust)
    private static float Reach(float factor, float trust)
    {
        IdeologyRules rules = IdeologyAxes.Rules;
        float chance = Math.Min(1f, MeetChance * Math.Max(0f, factor));
        return chance * rules.jump_share * rules.jump_reach + (1f - chance) * Math.Min(rules.max_step, chance * rules.step_scale) * trust;
    }

    // 全国的人平均听得进它几成
    private static float Trust(IdeologySurvey survey, IdeologyPoint target)
    {
        float sum = 0f;
        foreach (KeyValuePair<PartyIdeology, float> pair in survey.Shares)
            if (IdeologyAxes.HasAnchor(pair.Key))
                sum += pair.Value * Math.Max(0f, 1f - IdeologyAxes.MapDistance(IdeologyAxes.Anchor(pair.Key), target, survey.Mask) / IdeologyAxes.Rules.confidence);
        return sum;
    }

    public List<IdeologyPull> Pulls(IdeologySurvey survey)
    {
        var pulls = new List<IdeologyPull>();
        if (survey == null || survey.Empty) return pulls;
        void Add(IdeologyPullKind kind, IdeologyPoint target, float weight, PartyIdeology? ideology = null, SocialClass socialClass = default)
        {
            int best = -1;
            for (int axis = 0; axis < IdeologyAxes.Count; axis++)
                if (IdeologyAxes.Unlocked(survey.Mask, axis) && (best < 0 || Math.Abs(target[axis] - survey.Mean[axis]) > Math.Abs(target[best] - survey.Mean[best]))) best = axis;
            if (best < 0) return;
            float move = (target[best] - survey.Mean[best]) * weight;
            if (Math.Abs(move) >= Least) pulls.Add(new IdeologyPull(kind, ideology, socialClass, best, move > 0f, Math.Abs(move)));
        }
        // 一类理念里眼下流传的那些的中点
        void Toward(IdeologyPullKind kind, Func<PartyIdeology, bool> family, float share, float factor)
        {
            List<PartyIdeology> spread = survey.Places.Where(family).ToList();
            if (share <= 0f || spread.Count == 0) return;
            IdeologyPoint center = default;
            float trust = 0f;
            foreach (PartyIdeology ideology in spread)
            {
                center += IdeologyAxes.Anchor(ideology) * (1f / spread.Count);
                trust += Trust(survey, IdeologyAxes.Anchor(ideology)) / spread.Count;
            }
            Add(kind, center, share * Reach(factor, trust));
        }
        Toward(IdeologyPullKind.Prosperity, IdeologyFamilies.IsLiberal, TownShare * Prosperity, 1f + 1.5f * Prosperity);
        Toward(IdeologyPullKind.Industry, IdeologyFamilies.IsLabourMovement, TownShare * Industry, 1f + 1.5f * Industry);
        Toward(IdeologyPullKind.Landless, IdeologyFamilies.IsAgrarianRadical, TownShare * Landless, 1f + 1.5f * Landless);
        Toward(IdeologyPullKind.Settled, IdeologyFamilies.IsAgrarianTraditional, FarmShare * Settled * (1f - Decay), 1f + Settled);
        if (Foreign.HasValue && survey.Places.Contains(Foreign.Value))
            Add(IdeologyPullKind.Foreign, IdeologyAxes.Anchor(Foreign.Value),
                ForeignShare * Reach((1f + Math.Min(1f, ForeignPressure / 50f)) * External, Trust(survey, IdeologyAxes.Anchor(Foreign.Value))), Foreign);
        if (School.HasValue && survey.Share(School.Value) < SchoolUntil)
            Add(IdeologyPullKind.School, IdeologyAxes.Anchor(School.Value), SchoolPush, School);
        // 独尊的一家本来就在传，只算多出来的那一截，外加官学年年教的一点
        if (Orthodox.HasValue)
        {
            float trust = Trust(survey, IdeologyAxes.Anchor(Orthodox.Value));
            Add(IdeologyPullKind.Orthodox, IdeologyAxes.Anchor(Orthodox.Value),
                LocalShare * survey.Share(Orthodox.Value) * (Reach(1f + OrthodoxGain, trust) - Reach(1f, trust)) + 0.05f * Reach(1f + OrthodoxGain, trust), Orthodox);
        }
        foreach (KeyValuePair<PartyIdeology, float> book in Books)
            Add(IdeologyPullKind.Book, IdeologyAxes.Anchor(book.Key), Math.Min(1f, book.Value) * 0.5f, book.Key);
        // 时局：分两头带的，列离全国重心近的那头
        foreach (IdeologyMood mood in Moods)
        {
            IdeologyMoodPole pole = IdeologyAxes.PoleFor(survey.Mean, mood, survey.Mask);
            IdeologyPoint step = IdeologyAxes.Drift(survey.Mean, pole, mood.Level * IdeologyAxes.Rules.mood_pull, survey.Mask) - survey.Mean;
            int axis = 0;
            for (int i = 1; i < IdeologyAxes.Count; i++)
                if (Math.Abs(step[i]) > Math.Abs(step[axis])) axis = i;
            float move = step[axis];
            if (Math.Abs(move) >= Least) pulls.Add(new IdeologyPull(IdeologyPullKind.Mood, null, default, axis, move > 0f, Math.Abs(move), mood.Id));
        }
        // 阶层利益只列拉得最狠的一个
        IdeologyRules rules = IdeologyAxes.Rules;
        IdeologyPull? strongest = null;
        foreach (KeyValuePair<SocialClass, float> pair in survey.Classes)
        {
            float grievance = Grievances.TryGetValue(pair.Key, out float value) ? Math.Max(0f, Math.Min(1f, value)) : 0f;
            int before = pulls.Count;
            Add(IdeologyPullKind.Class, IdeologyAxes.ClassAnchor(pair.Key), pair.Value * (rules.class_pull + rules.class_pull_grievance * grievance), null, pair.Key);
            if (pulls.Count == before) continue;
            IdeologyPull pull = pulls[before];
            pulls.RemoveAt(before);
            if (strongest == null || pull.Strength > strongest.Value.Strength) strongest = pull;
        }
        if (strongest.HasValue) pulls.Add(strongest.Value);
        return pulls.OrderByDescending(pull => pull.Strength).ThenBy(pull => pull.Kind).ToList();
    }
}
