// 战争、同盟、国与国的好感。只管名册(谁在哪一边、谁同谁结盟)和好感的加总；
// 仗怎么打、何时议和是模组军团与战争系统的事，它们的补丁挂在这里的开战、停战、退出上。
//# hand War: Dispose getAsset getAttackers getDefenders getDuration getMainAttacker getMainDefender getYearStarted hasEnded hasKingdom isAttacker isDefender isInWarWith isMainAttacker isMainDefender isSameAs isTotalWar joinAttackers joinDefenders leaveWar lostWar prepare removeFromWar setWinner update
//# hand WarManager: endWar getNeutralKingdoms getWars hasWars newWar warStateChanged
//# hand Alliance: canJoin countWarriors hasWars isSame join leave hasSupremeKingdom hasSharedBordersWithKingdom isForcedType
//# hand AllianceManager: anyAlliances dissolveAlliance forceAlliance newAlliance
//# hand DiplomacyManager: getOpinion getRelation startWar
//# hand DiplomacyHelpers: isWarNeeded
//# hand DiplomacyHelpersRebellion: startRebellion
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using EmpireCraft.Server;
using EmpireCraft.Scripts.GeneralSystems;

public static partial class DiplomacyHelpers
{
    [MethodImpl(P.N)]
    public static bool isWarNeeded(Kingdom pKingdom)
    {
        if (pKingdom?.data == null || !pKingdom.isAlive() || !pKingdom.hasCapital() || pKingdom.hasEnemies())
            return false;
        var rules = SimGlobals.m;
        double lastWar = pKingdom.data.timestamp_last_war;
        if (lastWar >= 0d && Date.getYearsSince(lastWar) <= rules.diplomacy_years_war_timeout) return false;

        bool abstractPopulation = CityPopulationSystem.AbstractPopulationEnabled;
        int troops = abstractPopulation ? CityPopulationSystem.WarPotential(pKingdom) : pKingdom.countTotalWarriors();
        if (troops <= rules.diplomacy_years_war_min_warriors) return false;
        int housing = pKingdom.getPopulationTotalPossible();
        return pKingdom.countCities() >= 4 || housing <= 0 || pKingdom.getPopulationPeople() >= housing * 0.6f;
    }
}

public static partial class DiplomacyHelpersRebellion
{
    public static void startRebellion(Actor pActor, Plot pPlot, bool pCheckForHappiness)
    {
        if (pPlot == null || !RebellionSystem.CanContinueCityPlot(pActor, forced: !pCheckForHappiness)) return;
        City seat = pActor.city;
        Kingdom rebel = seat.makeOwnKingdom(pActor, pRebellion: true);
        if (rebel != null) rebel.setCapital(seat);
    }
}

public partial class War
{
    public IEnumerable<Kingdom> getAttackers() => _list_attackers;
    public IEnumerable<Kingdom> getDefenders() => _list_defenders;
    public Kingdom getMainAttacker() => main_attacker;
    public Kingdom getMainDefender() => main_defender;
    public bool hasKingdom(Kingdom pKingdom) => pKingdom != null && (_list_attackers.Contains(pKingdom) || _list_defenders.Contains(pKingdom));
    public bool isAttacker(Kingdom pKingdom) => pKingdom != null && _list_attackers.Contains(pKingdom);
    public bool isDefender(Kingdom pKingdom) => pKingdom != null && _list_defenders.Contains(pKingdom);
    public bool isMainAttacker(Kingdom pKingdom) => pKingdom != null && main_attacker == pKingdom;
    public bool isMainDefender(Kingdom pKingdom) => pKingdom != null && main_defender == pKingdom;
    public bool isSameAs(War pWar) => pWar == this;
    public WarTypeAsset getAsset() => AssetManager.war_types_library.get(data?.war_type ?? "normal");
    public bool isTotalWar() => getAsset()?.total_war == true;
    // 缺了主攻主守的坏仗不分胜负就收场(见 WarPatch.DropBrokenWar)，只记了收场的时候
    public bool hasEnded() => !isAlive() || data.winner != WarWinner.Nobody || data.died_time > 0d;
    internal bool ShimHasBothSides() => _list_attackers.Any(side => side?.isAlive() == true) &&
                                        _list_defenders.Any(side => side?.isAlive() == true);
    public int getDuration() => getAge();
    public int getYearStarted() => Date.getYear(data.created_time);

    // 读档和重新分配攻守时，把 WarData 中的阵营同步回运行时名单。
    public void prepare()
    {
        KingdomManager kingdoms = World.world.kingdoms;
        _list_attackers.Clear();
        _list_defenders.Clear();
        foreach (long id in data.list_attackers)
            if (kingdoms.get(id) is { } attacker) _list_attackers.Add(attacker);
        foreach (long id in data.list_defenders)
            if (kingdoms.get(id) is { } defender) _list_defenders.Add(defender);
        main_attacker = kingdoms.get(data.main_attacker);
        main_defender = kingdoms.get(data.main_defender);
        WarManager.ShimMembership++;
    }
    // 分了胜负这场仗就算结束(hasEnded)：两国交战的那张表跟着重建
    public void setWinner(WarWinner pWinner)
    {
        if (!hasEnded()) WarManager.ShimCount(this, pWinner);
        data.winner = pWinner;
        WarManager.ShimMembership++;
    }

    public bool isInWarWith(Kingdom pKingdom, Kingdom pTarget) =>
        _list_attackers.Contains(pKingdom) && _list_defenders.Contains(pTarget) || _list_defenders.Contains(pKingdom) && _list_attackers.Contains(pTarget);

    [MethodImpl(P.N)]
    public void joinAttackers(Kingdom pKingdom)
    {
        if (pKingdom == null || hasKingdom(pKingdom)) return;
        WarManager.ShimMembership++;
        _list_attackers.Add(pKingdom);
        data.list_attackers.Add(pKingdom.id);
    }

    [MethodImpl(P.N)]
    public void joinDefenders(Kingdom pKingdom)
    {
        if (pKingdom == null || hasKingdom(pKingdom)) return;
        WarManager.ShimMembership++;
        _list_defenders.Add(pKingdom);
        data.list_defenders.Add(pKingdom.id);
    }

    [MethodImpl(P.N)]
    public void leaveWar(Kingdom pKingdom) => removeFromWar(pKingdom, true);

    // 一国退出。主攻、主守退了由同边兵最多的接着打，没人接才收场。议和退出的记为和，败亡的记为负
    [MethodImpl(P.N)]
    public void removeFromWar(Kingdom pKingdom, bool pInPeace)
    {
        if (pKingdom == null || !isAlive()) return;
        bool died = !pInPeace || !pKingdom.isAlive();
        bool attacker = isAttacker(pKingdom);
        if (data.list_attackers.Remove(pKingdom.id)) (died ? data.died_attackers : data.past_attackers).Add(pKingdom.id);
        if (data.list_defenders.Remove(pKingdom.id)) (died ? data.died_defenders : data.past_defenders).Add(pKingdom.id);
        foreach (Kingdom foe in attacker ? _list_defenders : _list_attackers)
            if (World.world.diplomacy.getRelation(pKingdom, foe)?.data is { } relation) relation.timestamp_last_war_ended = World.world.getCurWorldTime();

        // 收场时两边名单还带着退出的这一国(同游戏里)：模组的结算要按名单认败方
        if (pKingdom == main_attacker)
        {
            if (Strongest(_list_attackers, pKingdom) is { } next) data.main_attacker = (main_attacker = next).id;
            else World.world.wars.endWar(this, pInPeace ? WarWinner.Peace : WarWinner.Defenders);
        }
        else if (pKingdom == main_defender)
        {
            if (Strongest(_list_defenders, pKingdom) is { } next) data.main_defender = (main_defender = next).id;
            else World.world.wars.endWar(this, pInPeace ? WarWinner.Peace : WarWinner.Attackers);
        }
        _list_attackers.Remove(pKingdom);
        _list_defenders.Remove(pKingdom);
        WarManager.ShimMembership++;
    }

    private static Kingdom Strongest(List<Kingdom> side, Kingdom leaving) =>
        side.Where(kingdom => kingdom != null && kingdom != leaving && kingdom.isAlive()).OrderByDescending(kingdom => kingdom.countTotalWarriors()).FirstOrDefault();

    // 一国败亡出局
    [MethodImpl(P.N)]
    public void lostWar(Kingdom pKingdom) => removeFromWar(pKingdom, false);

    // 丢光了城的主攻、主守，开战满这些年才判负(同游戏里)
    private const int CitylessYears = 10;

    // 每一步查一遍有没有人出局。战争目标、议和、判负都挂在这个方法的补丁上(见模组 WarPatch.update)，
    // 所以主循环一定要对每场在打的仗调它(见 ServerAi.StepWars)
    [MethodImpl(P.N)]
    public void update()
    {
        if (hasEnded()) return;
        Kingdom gone = Gone(main_attacker) ? main_attacker : Gone(main_defender) ? main_defender :
            _list_attackers.Concat(_list_defenders).FirstOrDefault(kingdom => !kingdom.isAlive());
        if (gone != null) lostWar(gone);
    }

    private bool Gone(Kingdom side) => side != null && (!side.isAlive() || side.countCities() == 0 && getDuration() > CitylessYears);

    [MethodImpl(P.N)]
    public override void Dispose()
    {
        setAlive(false);
        WarManager.ShimMembership++;
        _list_attackers.Clear();
        _list_defenders.Clear();
    }
}

public partial class WarManager
{
    [MethodImpl(P.N)]
    public War newWar(Kingdom pAttacker, Kingdom pDefender, WarTypeAsset pType)
    {
        if (pAttacker == null || pDefender == null || pAttacker == pDefender) return null;
        War war = newObject();
        war.data.war_type = pType?.id ?? "normal";
        war.data.name = pAttacker.name + " - " + pDefender.name;
        war.main_attacker = pAttacker;
        war.main_defender = pDefender;
        war.data.main_attacker = pAttacker.id;
        war.data.main_defender = pDefender.id;
        war.joinAttackers(pAttacker);
        war.joinDefenders(pDefender);
        pAttacker.data.timestamp_last_war = pDefender.data.timestamp_last_war = World.world.getCurWorldTime();
        return war;
    }

    [MethodImpl(P.N)]
    public void endWar(War pWar, WarWinner pWinner = WarWinner.Nobody)
    {
        if (pWar == null || !pWar.isAlive()) return;
        pWar.setWinner(pWinner);
        Kingdom attacker = pWar.main_attacker, defender = pWar.main_defender;
        if (attacker != null && defender != null)
        {
            DiplomacyRelation relation = World.world.diplomacy.getRelation(attacker, defender);
            if (relation?.data != null) relation.data.timestamp_last_war_ended = World.world.getCurWorldTime();
        }
        removeObject(pWar);
        pWar.Dispose();
    }

    // 一国眼下在打的仗(同原版：结束了的不算)。以前把名册从头查到尾、结束了的也算进去：
    // 模组在 endWar 上的补丁自己结算、不走原来的函数体，结束的仗就一直留在名册里(跑到三百年攒下上千场)，
    // 打过仗的国永远"有敌国"，问一次还要把上千场过一遍。现在按国记着各自在打的仗(同下面的敌国表一起重建)，
    // 结束的仗由 ShimSweepEnded 清出名册
    public IEnumerable<War> getWars(Kingdom pKingdom, bool pRandom = false)
    {
        if (pKingdom == null) yield break;
        EnemyIndex();
        if (!_warsOf.TryGetValue(pKingdom, out War[] wars)) yield break;
        for (int i = 0; i < wars.Length; i++)
            if (!wars[i].hasEnded() && wars[i].hasKingdom(pKingdom)) yield return wars[i];
    }

    public bool hasWars(Kingdom pKingdom)
    {
        if (pKingdom == null) return false;
        EnemyIndex();
        if (!_warsOf.TryGetValue(pKingdom, out War[] wars)) return false;
        for (int i = 0; i < wars.Length; i++)
            if (!wars[i].hasEnded() && wars[i].hasKingdom(pKingdom)) return true;
        return false;
    }

    // 结束了的仗清出名册(原版隔一会儿查一遍，见 ServerAi)。模组在结束那一刻要读的名单、战果当场都读完了
    // 收场的账(--run 收尾时报)：各种结局几场、平均打几年；没分胜负就清出名册的记在 Nobody 下
    private static readonly int[] ShimEndings = new int[5], ShimYears = new int[5];

    internal static void ShimCount(War pWar, WarWinner pWinner)
    {
        int at = Math.Clamp((int)pWinner, 0, 4);
        ShimEndings[at]++;
        ShimYears[at] += pWar.getDuration();
    }

    internal static string ShimEndingsLine()
    {
        string[] names = { "无果", "攻胜", "守胜", "议和", "并入" };
        int all = ShimEndings.Sum();
        return "收场 " + all + " 场，平均 " + (ShimYears.Sum() / (double)Math.Max(1, all)).ToString("0.0") + " 年：" +
               string.Join("、", names.Select((name, i) => name + " " + ShimEndings[i] + "(" + (ShimYears[i] / (double)Math.Max(1, ShimEndings[i])).ToString("0.0") + " 年)"));
    }

    internal int ShimSweepEnded()
    {
        int removed = 0;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            War war = list[i];
            if (war != null && !war.hasEnded() && war.ShimHasBothSides()) continue;
            if (war == null) list.RemoveAt(i);
            else
            {
                if (!war.hasEnded()) ShimCount(war, WarWinner.Nobody);
                removeObject(war);
                war.Dispose();
            }
            removed++;
        }
        if (removed > 0) ShimMembership++;
        return removed;
    }

    public bool hasWars(Alliance pAlliance) => pAlliance != null && pAlliance.kingdoms_list.Any(hasWars);

    // 两国交战(Kingdom.isInWarWith)：模组到处问(敌我、战线、外交)，以前每问一次把各场战争的两边名单挨个查一遍。
    // 现在按国记下各自的敌国，名单一变才重建：增减参战国都经 joinAttackers/joinDefenders/removeFromWar/Dispose(记一笔 ShimMembership)，
    // 读档直接往名单里加，靠名单的人数对不上来发现。重建好的表整张换上，别的线程读到的总是完整的一份
    internal static int ShimMembership;
    private Dictionary<Kingdom, HashSet<Kingdom>> _enemyIndex = new(), _allyIndex = new();
    private Dictionary<Kingdom, War[]> _warsOf = new();
    private long _enemyStamp = long.MinValue, _quickStamp = long.MinValue;
    private int _stampFrame = -1;

    // 同在某场仗的一边(Kingdom.isInWarOnSameSide)
    internal bool ShimSameSide(Kingdom a, Kingdom b)
    {
        if (a == null || b == null || a == b) return false;
        EnemyIndex();
        return _allyIndex.TryGetValue(a, out HashSet<Kingdom> allies) && allies.Contains(b);
    }

    private static readonly HashSet<Kingdom> NoEnemies = new();

    internal HashSet<Kingdom> ShimEnemiesOf(Kingdom kingdom) =>
        kingdom != null && EnemyIndex().TryGetValue(kingdom, out HashSet<Kingdom> enemies) ? enemies : NoEnemies;

    internal bool ShimAtWar(Kingdom a, Kingdom b)
    {
        if (a == null || b == null) return false;
        return EnemyIndex().TryGetValue(a, out HashSet<Kingdom> enemies) && enemies.Contains(b);
    }

    private Dictionary<Kingdom, HashSet<Kingdom>> EnemyIndex()
    {
        // 名单的变动都记了一笔(ShimMembership)、名册的增减看场数：这两样没变、这一步里又核过了，就是现成的。
        // 每步头一回问时把各场的人数过一遍(读档直接往名单里加、不记那一笔，靠人数对不上来发现)；
        // 以前每问一次都过一遍，问得最多的时候(战线分派、就近动员，一个月几十万次)全花在这上面
        long quick = ShimMembership * 1_000_003L + list.Count;
        int frame = UnityEngine.Time.frameCount;
        if (quick == _quickStamp && frame == _stampFrame) return _enemyIndex;
        long stamp = quick;
        for (int i = 0; i < list.Count; i++)
            stamp = stamp * 31 + list[i]._list_attackers.Count * 1009 + list[i]._list_defenders.Count + (list[i].hasEnded() ? 500009 : 0);
        _quickStamp = quick;
        _stampFrame = frame;
        if (stamp == _enemyStamp) return _enemyIndex;
        var index = new Dictionary<Kingdom, HashSet<Kingdom>>();
        var allies = new Dictionary<Kingdom, HashSet<Kingdom>>();
        var warsOf = new Dictionary<Kingdom, List<War>>();
        void Enlist(Kingdom side, War war)
        {
            if (side == null) return;
            if (!warsOf.TryGetValue(side, out List<War> wars)) warsOf[side] = wars = new List<War>();
            wars.Add(war);
        }
        static void Mark(Dictionary<Kingdom, HashSet<Kingdom>> into, Kingdom from, Kingdom to)
        {
            if (from == null || to == null) return;
            if (!into.TryGetValue(from, out HashSet<Kingdom> set)) into[from] = set = new HashSet<Kingdom>();
            set.Add(to);
        }
        static void Side(Dictionary<Kingdom, HashSet<Kingdom>> into, List<Kingdom> side)
        {
            foreach (Kingdom a in side)
                foreach (Kingdom b in side)
                    if (a != b) Mark(into, a, b);
        }
        for (int i = 0; i < list.Count; i++)
        {
            // 结束了的仗不算(名单要等清出名册时才清)
            if (list[i].hasEnded() || !list[i].ShimHasBothSides()) continue;
            foreach (Kingdom attacker in list[i]._list_attackers)
                foreach (Kingdom defender in list[i]._list_defenders)
                {
                    Mark(index, attacker, defender);
                    Mark(index, defender, attacker);
                }
            Side(allies, list[i]._list_attackers);
            Side(allies, list[i]._list_defenders);
            foreach (Kingdom attacker in list[i]._list_attackers) Enlist(attacker, list[i]);
            foreach (Kingdom defender in list[i]._list_defenders) Enlist(defender, list[i]);
        }
        var settled = new Dictionary<Kingdom, War[]>(warsOf.Count);
        foreach (KeyValuePair<Kingdom, List<War>> pair in warsOf) settled[pair.Key] = pair.Value.ToArray();
        _warsOf = settled;
        _allyIndex = allies;
        _enemyIndex = index;
        _enemyStamp = stamp;
        return index;
    }

    public ListPool<Kingdom> getNeutralKingdoms(Kingdom pKingdom, bool pOnlyWithoutWars = false, bool pOnlyWithoutAlliances = false)
    {
        var neutral = new ListPool<Kingdom>();
        foreach (Kingdom other in World.world.kingdoms.list)
        {
            if (other == pKingdom || !other.isAlive() || pKingdom.isInWarWith(other)) continue;
            if (pOnlyWithoutWars && hasWars(other)) continue;
            if (pOnlyWithoutAlliances && other.hasAlliance()) continue;
            neutral.Add(other);
        }
        return neutral;
    }

    public void warStateChanged()
    {
    }
}

public partial class Alliance
{
    public static bool isSame(Alliance pAlliance1, Alliance pAlliance2) => pAlliance1 != null && pAlliance1 == pAlliance2;

    [MethodImpl(P.N)]
    public bool canJoin(Kingdom pKingdom) =>
        pKingdom != null && pKingdom.isAlive() && !pKingdom.hasAlliance() && !kingdoms_list.Any(member => member.isInWarWith(pKingdom));

    public bool join(Kingdom pKingdom, bool pRecalc = true, bool pForce = false)
    {
        if (pKingdom == null || kingdoms_hashset.Contains(pKingdom)) return false;
        if (!pForce && !canJoin(pKingdom)) return false;
        pKingdom.getAlliance()?.leave(pKingdom);
        kingdoms_hashset.Add(pKingdom);
        kingdoms_list.Add(pKingdom);
        pKingdom.ShimAlliance = this;
        pKingdom.data.timestamp_alliance = World.world.getCurWorldTime();
        return true;
    }

    public void leave(Kingdom pKingdom, bool pRecalc = true)
    {
        if (pKingdom == null || !kingdoms_hashset.Remove(pKingdom)) return;
        kingdoms_list.Remove(pKingdom);
        if (pKingdom.ShimAlliance == this) pKingdom.ShimAlliance = null;
        if (kingdoms_list.Count < 2 && isAlive()) World.world.alliances.dissolveAlliance(this);
    }

    public int countWarriors() => kingdoms_list.Sum(member => member.countTotalWarriors());
    public bool hasWars() => World.world.wars.hasWars(this);
    public bool hasSupremeKingdom() => kingdoms_list.Any(member => member.isSupreme());
    public bool hasSharedBordersWithKingdom(Kingdom pKingdom) =>
        pKingdom != null && pKingdom.cities.Any(city => city.neighbours_kingdoms.Any(near => kingdoms_hashset.Contains(near)));
    public bool isForcedType() => false;
    public override IEnumerable<City> getCities() => kingdoms_list.SelectMany(member => member.cities);
}

public partial class AllianceManager
{
    public bool anyAlliances() => list.Count > 0;

    public Alliance newAlliance(Kingdom pKingdom, Kingdom pKingdom2)
    {
        if (pKingdom == null || pKingdom2 == null || pKingdom == pKingdom2) return null;
        Alliance alliance = newObject();
        alliance.data.name = pKingdom.name + " + " + pKingdom2.name;
        alliance.generateColor();
        alliance.join(pKingdom, true, true);
        alliance.join(pKingdom2, true, true);
        return alliance;
    }

    // 不问愿不愿意，直接结盟(一方已有盟的并进去)
    public bool forceAlliance(Kingdom pKingdom1, Kingdom pKingdom2)
    {
        if (pKingdom1 == null || pKingdom2 == null || pKingdom1 == pKingdom2) return false;
        Alliance existing = pKingdom1.getAlliance() ?? pKingdom2.getAlliance();
        if (existing == null) return newAlliance(pKingdom1, pKingdom2) != null;
        existing.join(pKingdom1, true, true);
        existing.join(pKingdom2, true, true);
        return true;
    }

    public void dissolveAlliance(Alliance pAlliance)
    {
        if (pAlliance == null || !pAlliance.isAlive()) return;
        foreach (Kingdom member in pAlliance.kingdoms_list.ToArray())
            if (member.ShimAlliance == pAlliance) member.ShimAlliance = null;
        pAlliance.kingdoms_list.Clear();
        pAlliance.kingdoms_hashset.Clear();
        removeObject(pAlliance);
    }
}

public partial class DiplomacyManager
{
    private readonly Dictionary<(long, long), DiplomacyRelation> _relations = new();

    public DiplomacyRelation getRelation(Kingdom pK1, Kingdom pK2)
    {
        if (pK1 == null || pK2 == null) return null;
        (long, long) key = pK1.id < pK2.id ? (pK1.id, pK2.id) : (pK2.id, pK1.id);
        if (!_relations.TryGetValue(key, out DiplomacyRelation relation))
        {
            relation = newObject();
            relation.data.timestamp_last_war_ended = -1d;
            _relations[key] = relation;
        }
        return relation;
    }

    public override void clear()
    {
        _relations.Clear();
        base.clear();
    }

    // 存读档：两国之间记着的那点往来(上回停战是什么时候)
    internal IEnumerable<KeyValuePair<(long, long), DiplomacyRelation>> ShimRelations => _relations;

    internal void ShimRestoreRelation(long first, long second, DiplomacyRelationData data)
    {
        if (data == null) return;
        _relations[first < second ? (first, second) : (second, first)] = ShimRestore(data);
    }

    // 好感：库里登记的各条(模组加的那些都在)逐条算、加总
    public KingdomOpinion getOpinion(Kingdom k1, Kingdom k2)
    {
        var opinion = new KingdomOpinion();
        if (k1 == null || k2 == null) return opinion;
        foreach (OpinionAsset entry in AssetManager.opinion_library.list)
        {
            if (entry?.calc == null) continue;
            int value;
            try
            {
                value = entry.calc(k1, k2);
            }
            catch (Exception)
            {
                continue;
            }
            if (value == 0) continue;
            opinion.results[entry] = value;
            opinion.total += value;
        }
        return opinion;
    }

    [MethodImpl(P.N)]
    public War startWar(Kingdom pAttacker, Kingdom pDefender, WarTypeAsset pAsset, bool pLog = true) => World.world.wars.newWar(pAttacker, pDefender, pAsset);
}
