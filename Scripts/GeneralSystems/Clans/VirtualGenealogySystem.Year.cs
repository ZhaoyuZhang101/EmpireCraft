using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 族谱年结：虚拟族人的寿终与添丁，一年一轮，三步走——
//   · 抄：主线程分帧把在世族人的年纪、天年、子女数与各家人数抄成快照(只取数，每人一微秒上下)；
//   · 算：几个核一并算出谁寿终、哪家添丁(GenealogyRules，只读快照，按人按年掷数)；
//   · 办：主线程分帧落实。只办真有事的人，落实前再核对一遍(算的时候他可能战死、即位、落成了实体)。
// 以前是一条队列逐个在世的人查过去、掷一年份的生育，每帧只给一两毫秒：快进时一年只有三四十帧，一万多人要几十年才轮一遍。
// 用户 2026-12-16："族谱貌似丢失的很严重很少能看到千年家族""多半都是虚空人"——那份 800 年的存档里，百岁以上的三千多人没人收，
// 死亡年龄中位数从 64 涨到 109，生育也只剩几十分之一，世家全靠过继。一轮真跨了几年的，生育照补这几年(身故按年数复合)。
// 一轮要在一年里办完：每帧给多少时间照余下的活与离期限还剩的帧数算(见 KeepPace、FrameGrantRules.LineagePace)
public static partial class VirtualGenealogySystem
{
    private enum YearStep
    {
        Idle,
        Copy,
        Settle
    }

    // 一个在世族人(快照)
    private struct Row
    {
        public long Id;
        public int Age, Limit;
        // 关着真实年龄时原版曲线这一年的机会
        public double Native;
        // 君主、储君、元老：天年另有锚定，办的时候逐个问(见 RealisticAgeSystem.DeathDue)
        public bool Special;
    }

    // 一家(快照)
    private sealed class HouseRow
    {
        public long Id;
        public GenealogyRules.Rank Rank;
        public int Alive, Heirs;
        public bool MaleLine;
        public readonly List<GenealogyRules.Parent> Parents = new();
        public List<GenealogyRules.Birth> Born;
    }

    private static YearStep _step;
    private static List<long> _copyIds;
    private static int _copied;
    private static readonly List<Row> Rows = new();
    private static readonly Dictionary<long, HouseRow> HouseRows = new();
    private static readonly List<long> Dying = new();
    private static readonly List<GenealogyRules.Birth> Births = new();
    private static int _deathAt, _birthAt, _elapsed, _died, _born;
    private static double _roundNow, _copyMs, _solveMs, _settleMs;
    private const double YearBudget = 1.5d;

    #region 照期限走

    // 单件耗时(毫秒)，边办边量(平滑)：抄一人、办一笔寿终、添一名丁；上一轮平均每年办生死花多少。拿它们估余下的活
    private static double _copyCost = 0.01d, _deathCost = 0.3d, _birthCost = 0.1d, _settleYearly = 100d;
    // 一帧过多少年(平滑)：上回量的世界时间与帧号
    private static double _yearsPerFrame, _paceAt = -1d;
    private static int _paceFrame = -1;
    // 这一帧已经给了年结多少毫秒
    private static int _yearFrame = -1;
    private static double _yearSpent;

    private static double Smooth(double old, double value, double weight) => old + (value - old) * weight;

    // 这一轮余下的活(毫秒)
    private static double WorkLeft => _step switch
    {
        YearStep.Copy => (_copyIds.Count - _copied) * _copyCost + _settleYearly * _elapsed,
        YearStep.Settle => (Dying.Count - _deathAt) * _deathCost + (Births.Count - _birthAt) * _birthCost,
        _ => 0d
    };

    // 年结照期限走(由 CityPopulationSystem.TickLineages 每帧在族谱、世家都轮过以后调)：这一帧轮到的不够赶上期限，就借时补足，
    // 不同瘦身、世家分。够了(本来就有预算、活少)什么也不做
    public static void KeepPace(double frameMilliseconds)
    {
        if (World.world == null) return;
        double now = World.world.getCurWorldTime();
        int frame = UnityEngine.Time.frameCount;
        if (_paceAt >= 0d && now >= _paceAt && frame > _paceFrame)
        {
            double years = (now - _paceAt) / 60d / (frame - _paceFrame);
            // 停着不走的帧不算；头一回直接取
            if (years > 0d) _yearsPerFrame = _yearsPerFrame > 0d ? Smooth(_yearsPerFrame, years, 0.05d) : years;
        }
        _paceAt = now;
        _paceFrame = frame;
        if (_step == YearStep.Idle) return;
        double pace = FrameGrantRules.LineagePace(WorkLeft, (now - _roundNow) / 60d, _elapsed, _yearsPerFrame, frameMilliseconds) -
                      (_yearFrame == frame ? _yearSpent : 0d);
        if (pace < 0.05d) return;
        using (SimulationFrameBudget.Grant(pace)) TickRound(pace);
    }

    #endregion

    private static void ResetYear()
    {
        _step = YearStep.Idle;
        _copyIds = null;
        Rows.Clear();
        HouseRows.Clear();
        Dying.Clear();
        Births.Clear();
    }

    private static void StartYear(double now, double last)
    {
        _elapsed = last < 0d || now < last ? 1 : Math.Max(1, (int)Math.Round((now - last) / 60d));
        _roundNow = now;
        ResetYear();
        _copyIds = VirtualIds.ToList();
        _copied = _deathAt = _birthAt = _died = _born = 0;
        _copyMs = _solveMs = _settleMs = 0d;
        FamilyRoots.BeginRound();
        _step = YearStep.Copy;
    }

    // 走一段(至多 budget 毫秒)；这一轮办完时返回 true
    private static bool TickYear(double budget)
    {
        if (_step == YearStep.Idle) return false;
        using var frameWork = SimulationFrameBudget.Measure();
        long started = Stopwatch.GetTimestamp();
        double Spent() => (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
        bool done = TickYear(budget, Spent);
        int frame = UnityEngine.Time.frameCount;
        _yearSpent = (_yearFrame == frame ? _yearSpent : 0d) + Spent();
        _yearFrame = frame;
        return done;
    }

    private static bool TickYear(double budget, Func<double> spent)
    {
        if (_step == YearStep.Copy)
        {
            int from = _copied;
            while (_copied < _copyIds.Count && SimulationFrameBudget.HasTime)
            {
                // 看钟本身也要时间，二十来个人看一回
                for (int i = 0; i < 24 && _copied < _copyIds.Count; i++) Copy(_copyIds[_copied++]);
                if (spent() >= budget) break;
            }
            double copied = spent();
            _copyMs += copied;
            if (_copied > from) _copyCost = Smooth(_copyCost, copied / (_copied - from), 0.1d);
            if (_copied < _copyIds.Count) return false;
            long solving = Stopwatch.GetTimestamp();
            Solve();
            _solveMs = (Stopwatch.GetTimestamp() - solving) * 1000d / Stopwatch.Frequency;
            FamilyRoots.EndRound();
            _step = YearStep.Settle;
            return false;
        }
        double at = spent();
        while (SimulationFrameBudget.HasTime && at < budget)
        {
            if (_deathAt < Dying.Count)
            {
                Guarded(Dying[_deathAt++], id => SettleDeath(id));
                double after = spent();
                _deathCost = Smooth(_deathCost, after - at, 0.02d);
                at = after;
            }
            else if (_birthAt < Births.Count)
            {
                GenealogyRules.Birth birth = Births[_birthAt++];
                Guarded(birth.Parent, _ => SettleBirth(birth));
                double after = spent();
                _birthCost = Smooth(_birthCost, after - at, 0.02d);
                at = after;
            }
            else
            {
                _settleMs += at;
                _settleYearly = _settleMs / Math.Max(1, _elapsed);
                if (_died + _born > 0)
                    LogService.LogInfo($"[EmpireCraft][族谱年结] 在世 {_copyIds.Count} 人、隔 {_elapsed} 年：寿终 {_died}、添丁 {_born}；" +
                                       $"抄 {_copyMs:0.0}、算 {_solveMs:0.0}、办 {_settleMs:0.0} 毫秒，历时 {(World.world.getCurWorldTime() - _roundNow) / 60d:0.00} 年");
                ResetYear();
                return true;
            }
        }
        _settleMs += spent();
        return false;
    }

    private static void Guarded(long id, Action<long> work)
    {
        try
        {
            work(id);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 族谱年结失败({id}): {exception.Message}");
        }
    }

    #region 抄

    private static void Copy(long id)
    {
        PersonalClanIdentity person = SpecificClanManager.getPerson(id);
        if (person == null || !person.is_alive || !person.is_virtual)
        {
            VirtualIds.Remove(id);
            return;
        }
        PersonView view = PersonView.Of(person);
        int age = person.age;
        var row = new Row { Id = id, Age = age, Limit = int.MaxValue };
        if (!person.virtual_immortal)
        {
            if (RealisticAgeSystem.Enabled)
            {
                row.Special = RealisticAgeSystem.IsRoyal(view);
                row.Limit = RealisticAgeSystem.NaturalDeathAge(id, RealisticAgeSystem.MeanDeathAge(view));
            }
            else if (RealisticAgeSystem.OldAgeEnabled) row.Native = RealisticAgeSystem.NativeYearly(person);
        }
        Rows.Add(row);
        SpecificClan clan = person._specificClan;
        if (clan == null || !CityPopulationSystem.AbstractPopulationEnabled) return;
        FamilyRoots.Note(clan, person, age);
        if (!HouseRows.TryGetValue(clan.id, out HouseRow house))
            HouseRows[clan.id] = house = new HouseRow
            {
                Id = clan.id, Rank = RankOf(clan), Alive = clan.Count, MaleLine = clan.isMalePriority()
            };
        if (!person.is_main || person.is_concubine || !person.IsHeirPriority()) return;
        if (age < 40) house.Heirs++;
        GenealogyRules rules = GenealogyRules.Config;
        // 这一轮跨的那几年里在生育年纪上的都算
        if (age < rules.birth_from || age - _elapsed > rules.Of(house.Rank).until) return;
        double now = _roundNow / 60d;
        double born = person.birth_time >= 0d ? person.birth_time / 60d : now - age;
        house.Parents.Add(new GenealogyRules.Parent
        {
            Id = id, Born = born, Until = row.Limit == int.MaxValue ? double.MaxValue : born + Math.Max(row.Limit, age - _elapsed) + 1d,
            Children = person.children.Count(child => SpecificClanManager.getPerson(child)?.is_alive == true)
        });
    }

    internal static GenealogyRules.Rank RankOf(SpecificClan clan) =>
        IsRulingLineage(clan) ? GenealogyRules.Rank.Royal
        : clan.gentry ? GenealogyRules.Rank.Great
        : GentrySystem.IsLanded(clan) ? GenealogyRules.Rank.Local
        : GenealogyRules.Rank.Common;

    #endregion

    #region 算

    private static void Solve()
    {
        GenealogyRules rules = GenealogyRules.Config;
        Row[] rows = Rows.ToArray();
        HouseRow[] houses = HouseRows.Values.Where(house => house.Parents.Count > 0).OrderBy(house => house.Id).ToArray();
        int year = (int)Math.Floor(_roundNow / 60d), elapsed = _elapsed;
        double now = _roundNow / 60d;
        var dies = new bool[rows.Length];
        double slack = rules.Slack(rows.Length);
        const int Block = 1024;
        int blocks = (rows.Length + Block - 1) / Block;
        int teams = Math.Max(1, (houses.Length + 255) / 256);
        ParallelWork.For(blocks + teams, job =>
        {
            if (job < blocks)
            {
                for (int i = job * Block; i < Math.Min(rows.Length, (job + 1) * Block); i++)
                {
                    Row row = rows[i];
                    dies[i] = row.Special || (row.Native > 0d
                        ? GenealogyRules.DiesNative(row.Id, row.Native, year, elapsed)
                        : row.Limit != int.MaxValue && rules.Dies(row.Id, row.Age, row.Limit, year, elapsed));
                }
                return;
            }
            for (int i = job - blocks; i < houses.Length; i += teams)
            {
                HouseRow house = houses[i];
                house.Born = rules.Births(house.Id, house.Rank, house.Parents, house.Alive, house.Heirs, now, elapsed, house.MaleLine, slack);
            }
        });
        // 君主、储君先办：一轮要办好些帧，国君到了天年的别排在上千个族人后面
        for (int i = 0; i < rows.Length; i++)
            if (dies[i] && rows[i].Special) Dying.Add(rows[i].Id);
        for (int i = 0; i < rows.Length; i++)
            if (dies[i] && !rows[i].Special) Dying.Add(rows[i].Id);
        foreach (HouseRow house in houses)
            if (house.Born != null) Births.AddRange(house.Born);
    }

    #endregion

    #region 办

    private static void SettleDeath(long id)
    {
        PersonalClanIdentity person = SpecificClanManager.getPerson(id);
        if (person == null || !person.is_alive || !person.is_virtual) return;
        if (RealisticAgeSystem.Enabled && !Due(person)) return;
        Die(person);
        _died++;
    }

    // 办的时候再核对一遍：君主、储君(也许是算完之后才立的)按锚定问；算的时候在君位储位、这会儿已经不在的照常人的天年，没到的不收
    private static bool Due(PersonalClanIdentity person)
    {
        PersonView view = PersonView.Of(person);
        if (!RealisticAgeSystem.IsRoyal(view)) return person.age >= RealisticAgeSystem.NaturalDeathAge(person);
        if (!RealisticAgeSystem.IsVirtualAgeDeathDue(person)) return false;
        // 早过了锚定天年的(旧档里年结落后时攒下的)同常人一样按人错开，不在同一年里一下换掉好些国君
        return GenealogyRules.Config.Dies(person.id, person.age, RealisticAgeSystem.RoyalLifespan(view), (int)Math.Floor(_roundNow / 60d), _elapsed);
    }

    private static void SettleBirth(GenealogyRules.Birth birth)
    {
        PersonalClanIdentity parent = SpecificClanManager.getPerson(birth.Parent);
        SpecificClan clan = parent?._specificClan;
        if (clan == null) return;
        // 西方王室的孩子多夭折，夭折的不入谱(见 RoyalHouseSystem.WesternChildDeath)
        if (IsRulingLineage(clan) &&
            UnityEngine.Random.value < RoyalHouseSystem.WesternChildDeath(KinRoster.KingdomOf(parent), parent)) return;
        PersonalClanIdentity child = Newborn(clan, parent, birth.Year * 60d, birth.Son ? ActorSex.Male : ActorSex.Female);
        if (child != null) _born++;
    }

    // 谱上添一名虚拟子女(孩子本就算在所在城的背景人口里，人口的生育由人口数据层结算，这里只给族谱记上名字)
    private static PersonalClanIdentity Newborn(SpecificClan clan, PersonalClanIdentity parent, double born, ActorSex sex)
    {
        double now = World.world.getCurWorldTime();
        born = Math.Min(born, now - 0.01d);
        var child = new PersonalClanIdentity
        {
            id = OverallHelperFunc.IdGenerator.NextId(),
            specific_clan_id = clan.id,
            actor_id = -1L,
            is_alive = true,
            is_virtual = true,
            virtual_since = now,
            virtual_city_id = parent.virtual_city_id > 0 ? parent.virtual_city_id : parent._actor?.city?.data?.id ?? -1L,
            recordedAge = Math.Max(0, (int)((now - born) / 60d)),
            birthday = Date.getDate(born),
            birth_time = born,
            sex = sex,
            species = parent.species,
            culture = parent.culture,
            generation = parent.generation + 1,
            is_main = true
        };
        if (parent.isMale()) child.father = parent.id;
        else child.mother = parent.id;
        // 私生子的后人照旧不在次序里(见 WedlockSystem)
        if (parent.Natural)
        {
            child.birth_status = PersonalClanIdentity.NaturalBorn;
            child.disinherited = true;
        }
        child.name = ChildName(clan, child, parent);
        clan.Upsert(child);
        SpecificClanManager._globalPersonLookup[child.id] = child;
        parent.children.Add(child.id);
        VirtualIds.Add(child.id);
        return child;
    }

    #endregion
}
