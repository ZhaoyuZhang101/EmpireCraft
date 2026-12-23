using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 地图上看打仗要的数(玩家反映"军团加入战争的时候没有箭头和进度指示"，2026-12-21)，只读，不改战局：
//   · 每支军该画什么箭头：进攻、赶来守城、溃退，指着哪块地，实心几成。路上是走完几成(见 CorpsSystem.MarchShare)，
//     接了战是眼前这块地吃下几成(见 FrontSystem.Smooth)；
//   · 一座城的仗打到哪了：城里的地被占了几成、眼下是推进、相持还是被推回；
//   · 每支军眼下在做什么(玩家反映"不知道这些军队在干嘛，实际感觉就是他们像是在无所事事")：兵牌照它画动作，见 PoseOf。
// 画法见 CorpsMapRenderer、CorpsArrows
public static partial class FrontSystem
{
    // March 是平时的行军(调防、回营、开赴边境)，只指路，没有进度
    public enum ArrowKind { None, Attack, Reinforce, Retreat, March }

    // 兵牌上画的动作。先后就是合并几支军时谁先说了算(见 CorpsMapRenderer)：平时的在前，交战的在后
    public enum Pose { Camp, Rest, Refill, March, Hold, Retreat, Sea, Fleet, Muster, Aid, Advance, Siege, Fight }

    // 组织度低于它的算在休整
    private const float RestBelow = 60f;

    // 两国敌友，同一帧里记着：重排兵牌时一支军要问好几遍，每问一遍都要翻一遍各场战争，全图却只有几十对国
    // (用户 2026-12-22 大战时归组一回近十毫秒)。只给画图用，结算照旧当场问
    private static readonly Dictionary<(long, long), bool> Foes = new(), Mates = new();
    private static int _stanceFrame = -1;

    private static void SyncStances()
    {
        if (_stanceFrame == Time.frameCount) return;
        _stanceFrame = Time.frameCount;
        Foes.Clear();
        Mates.Clear();
    }

    private static bool IsFoe(Kingdom a, Kingdom b)
    {
        if (a?.data == null || b?.data == null) return false;
        SyncStances();
        if (!Foes.TryGetValue((a.id, b.id), out bool foe)) Foes[(a.id, b.id)] = foe = Hostile(a, b);
        return foe;
    }

    private static bool IsMate(Kingdom a, Kingdom b)
    {
        if (a?.data == null || b?.data == null) return false;
        SyncStances();
        if (!Mates.TryGetValue((a.id, b.id), out bool mate)) Mates[(a.id, b.id)] = mate = Friendly(a, b);
        return mate;
    }

    // 这支军眼下在做什么：驻守、休整、补兵、行军、守着、溃退、渡海、等着开打、赶去守城、开往前线、守城接战、进攻接战
    public static Pose PoseOf(Kingdom kingdom, CorpsData corps)
    {
        // 附编的跟着大军走，大军在做什么它就在做什么
        if (CorpsAttachment.HostOf(corps) is { corps: not null } lead && lead.corps.zone_id == corps.zone_id) (kingdom, corps) = lead;
        if (corps.embarked) return Pose.Sea;
        bool moving = CorpsSystem.OnTheMove(corps);
        if (corps.task is "attack" or "defend")
        {
            bool attack = corps.task == "attack";
            if (Arrived(corps) && Engaging(kingdom, corps)) return attack ? Pose.Fight : Pose.Siege;
            return moving ? attack ? Pose.Advance : Pose.Aid : attack ? Pose.Muster : Pose.Hold;
        }
        if (moving) return corps.task == "retreat" ? Pose.Retreat : Pose.March;
        if (corps.org < RestBelow && corps.supply >= 0.5f) return Pose.Rest;
        return CorpsSystem.Refilling(corps) ? Pose.Refill : Pose.Camp;
    }

    // 盯着的那座城眼下正打着，它在其中一边
    private static bool Engaging(Kingdom kingdom, CorpsData corps)
    {
        City city = corps.sector_city_id >= 0 ? World.world.cities.get(corps.sector_city_id) : null;
        if (city?.data == null || city.isRekt()) return false;
        if (PushOf(city, out _)) return true;
        return Battles.TryGetValue(city.id, out BattleView battle) && WarMonthsSince(battle.time) <= 1 && StillFighting(battle) &&
               (corps.task == "defend" || World.world.kingdoms.get(battle.attacker_id) is { } attacker && IsMate(attacker, kingdom));
    }

    public struct ArrowView
    {
        public ArrowKind Kind;
        // 指着的地块；From 是箭头从哪块地起(在海上的军从登陆的海滩起)，空着就从兵牌起
        public TileZone Target, From;
        public float Fill;
        // 进攻打的是哪一国
        public Kingdom Foe;
    }

    public struct PushView
    {
        public Kingdom Side;
        public TileZone Zone;
        // 守方在收复
        public bool Retake;
        public float Progress;
        // +1 推进 / 0 停住 / -1 被推回
        public int Direction;
    }

    // 一座城眼下的推进线(平滑国界才有)
    public static bool PushOf(City city, out PushView view)
    {
        view = default;
        if (city?.data == null || !Pushes.TryGetValue(city.id, out Push push)) return false;
        Kingdom side = World.world.kingdoms.get(push.Side);
        TileZone zone = CorpsSystem.ZoneById(push.Zone);
        if (side?.data == null || side.isRekt() || zone?.centerTile == null) return false;
        view = new PushView { Side = side, Zone = zone, Retake = push.Retake, Progress = Mathf.Clamp01(push.Progress), Direction = push.Direction };
        return true;
    }

    public static ArrowView ArrowOf(Kingdom kingdom, CorpsData corps)
    {
        ArrowView view = default;
        if (kingdom == null || corps == null || corps.strength < 1f) return view;
        // 附编的跟着大军走，大军那支箭头就是它的
        if (CorpsAttachment.HostOf(corps).corps != null) return view;
        TileZone goal = TargetZone(corps);
        bool arrived = !corps.embarked && Arrived(corps);
        if (corps.task is not ("attack" or "defend" or "retreat"))
        {
            // 走不动的、只挪一两块地的不画
            if (arrived || goal?.centerTile == null || !CorpsSystem.OnTheMove(corps)) return view;
            view.Kind = ArrowKind.March;
            view.Target = goal;
            return view;
        }
        if (corps.task == "retreat")
        {
            if (corps.embarked || arrived || goal == null) return view;
            view.Kind = ArrowKind.Retreat;
            view.Target = goal;
            return view;
        }
        City city = corps.sector_city_id >= 0 ? World.world.cities.get(corps.sector_city_id) : null;
        if (city?.data == null || city.isRekt()) return view;
        bool pushing = PushOf(city, out PushView push) && (push.Side == kingdom || IsMate(kingdom, push.Side));
        if (corps.task == "defend")
        {
            // 守着的不画；正把丢了的地夺回来的、还在路上的才画
            if (corps.embarked || arrived && !(pushing && push.Retake) || !arrived && !CorpsSystem.OnTheMove(corps)) return view;
            view.Kind = ArrowKind.Reinforce;
            view.Target = arrived ? push.Zone : goal;
            view.Fill = arrived ? push.Progress : CorpsSystem.MarchShare(corps);
            return view;
        }
        BattleView battle = null;
        bool fighting = pushing || Battles.TryGetValue(city.id, out battle);
        // 还没到、又没在走的(等船、没路)：不画，免得箭头一直流着、军却原地不动
        if (!arrived && !corps.embarked && !CorpsSystem.OnTheMove(corps)) return default;
        view.Target = pushing ? push.Zone : (battle == null ? null : CorpsSystem.ZoneById(battle.zone_id)) ?? city.getTile()?.zone ?? goal;
        if (view.Target?.centerTile == null) return default;
        view.Kind = ArrowKind.Attack;
        // 到了城下、还没接战(等后面的军到齐)的照路上算
        view.Fill = !arrived || !fighting ? CorpsSystem.MarchShare(corps) : pushing ? push.Progress : battle.taken > 0 && !SmoothActive ? 1f : 0f;
        view.Foe = IsFoe(kingdom, city.kingdom) ? city.kingdom : Controller(view.Target);
        if (corps.embarked) view.From = CorpsSystem.ZoneById(corps.landing_zone_id) ?? goal;
        return view;
    }

    // 这座城被敌军占了几块地(提示框、交战牌子同一个数)
    public static int OccupiedZones(City city)
    {
        if (city?.zones == null || !city.HasOccupiedZones()) return 0;
        int count = 0;
        foreach (TileZone zone in city.zones)
            if (zone != null && IsFoe(city.kingdom, Controller(zone))) count++;
        return count;
    }

    // 交战牌子上的占领进度(0~1，算在攻方那一头)：占下的地块，加上正在吃的这一块的几成。
    // 记的是收复战时(攻方是城主的友军)，攻方那一头是已收复的
    public static float BattleShare(City city, BattleView battle)
    {
        int total = city?.zones?.Count ?? 0;
        if (total == 0) return 0f;
        float taken = OccupiedZones(city);
        if (PushOf(city, out PushView push)) taken += push.Retake ? -push.Progress : push.Progress;
        float share = Mathf.Clamp01(taken / total);
        return battle != null && IsMate(World.world.kingdoms.get(battle.attacker_id), city.kingdom) ? 1f - share : share;
    }

    // 这支军正替攻方打着这一仗：它盯着的那座城有会战，它是攻方一边的
    public static bool Presses(Kingdom kingdom, CorpsData corps) =>
        corps != null && corps.sector_city_id >= 0 && corps.strength >= 1f && corps.task is "attack" or "defend" &&
        Battles.TryGetValue(corps.sector_city_id, out BattleView battle) && World.world.kingdoms.get(battle.attacker_id) is { } attacker && IsMate(attacker, kingdom);

    // 会战记着一个多月，打完的牌子早些撤：城已到手(或已收复干净)的、攻方上个月就退了的。pressed 是攻方还有军在打(见 Presses)
    public static bool BattleOver(City city, BattleView battle, bool pressed)
    {
        if (city?.data == null || city.isRekt()) return true;
        if (PushOf(city, out _)) return false;
        if (IsMate(World.world.kingdoms.get(battle.attacker_id), city.kingdom)) return OccupiedZones(city) == 0;
        return !pressed && Date.getMonthsSince(battle.time) >= 1;
    }

    // 攻方眼下：1 在推进、0 相持、-1 被推回(攻方的军都退了也算)
    public static int BattleTrend(City city, BattleView battle, bool pressed = true)
    {
        if (PushOf(city, out PushView push)) return push.Retake ? -push.Direction : push.Direction;
        if (!pressed) return -1;
        // 没开平滑国界的按月占地，看上回结算拿没拿下地
        return battle != null && battle.taken > 0 && !SmoothActive ? 1 : 0;
    }
}
