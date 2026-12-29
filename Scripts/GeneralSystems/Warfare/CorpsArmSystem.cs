using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 兵种：每支军成军时按本文化的科技定一个兵种(存档 CorpsData.arm)，决定兵牌图标、行军方式、军饷与(纯净地图下的)战力。
//   成军时的编成：古代步兵、弓兵，青铜铸造后有车兵，冶铁后改出骑兵；火绳枪后出火枪兵，火药后有炮兵，膛线后出步枪兵；
//   摩托化后出装甲车，装甲战出坦克，航空出直升机，战略航空出战斗机、轰炸机；义军一律是民兵。
//   红夷大炮(用户 2026-10-17 选"加红夷大炮")：研究后炮兵改出重炮营——攻城强(守方堑壕只剩一半、城池守势减弱、
//   城中团练抵抗剩七成，见 FrontSystem.ResolveCity)，行军更慢、军饷更高；旧炮兵可以换装成重炮营。
//   同一时代各兵种按权重分配(按军号散列，固定不变)，一国几支军自然有步有骑有炮。
// 换装：研究出新装备后旧军不会自动换装——步兵、弓兵 → 火枪兵 → 步枪兵；车兵 → 骑兵 → 装甲车；直升机 → 战斗机。
//   换装费 = 换装后一年的军饷，从本国国库出；各国每月视财力换一支(国库至少留两倍费用)，前线的军优先；
//   军事页可以点"换装"直接换(照样花钱)。换装后要重新操练，组织度 -25。
// 军饷：装备越先进越贵(CorpsSystem.PayUpkeep 按兵种加权)：民兵 0.6 倍，步兵、弓兵 1，火枪 1.2，车兵 1.3，骑兵、步枪 1.5，
//   炮兵 1.8，装甲车 2.5，坦克 3.2，直升机 3.5，战斗机 4，轰炸机 4.5。
// 行军(CorpsSystem.SecondTick、StepTowardTarget)：
//   · 速度：步兵类 1 倍，民兵 0.8，炮兵 0.75，车兵 1.3，骑兵 1.6，装甲车 2，坦克 1.6，直升机 2.4，战斗机 3.2，轰炸机 2.8；
//   · 山地、沼泽、丛林：步兵类剩一半，骑兵剩四成，车兵、炮兵、装甲车、坦克剩三成；飞机不受地形影响；
//   · 优先走路网(见 RoadNetwork)：离开道路步兵类剩八成五、民兵九成，骑兵八成，车兵七成，炮兵六成五，坦克六成，装甲车五成五；
//     寻路按代价走(路上的地块代价 1，路外按兵种加价，山地沼泽丛林再加)，所以宁可绕一段路走大道；
//   · 飞机直线飞越高山与海面，不必去港口登船；陆军照旧绕开高山、跨海要登船。
// 战力(纯净地图模式，见 FrontSystem.Firepower)：人物、载具都是数据，不靠 WarBox 的实体载具，按兵种定火力倍数。
public static class CorpsArmSystem
{
    // 追加在末尾，保持存档里的兵种编号不变
    public enum Arm { Infantry, Archer, Chariot, Cavalry, Musket, Rifle, Artillery, Mechanized, Tank, Helicopter, Fighter, Bomber, Militia, HeavyArtillery }

    public const string HeavyCannonTech = "hongyi_cannon";

    private readonly struct Spec
    {
        public readonly float Speed, Rough, OffRoad, Upkeep, Power;
        public readonly bool Flies;
        public Spec(float speed, float rough, float offRoad, float upkeep, float power, bool flies = false)
        {
            Speed = speed;
            Rough = rough;
            OffRoad = offRoad;
            Upkeep = upkeep;
            Power = power;
            Flies = flies;
        }
    }

    private static readonly Dictionary<Arm, Spec> Specs = new()
    {
        [Arm.Infantry] = new Spec(1f, 0.5f, 0.85f, 1f, 1f),
        [Arm.Archer] = new Spec(1f, 0.5f, 0.85f, 1f, 1.05f),
        [Arm.Chariot] = new Spec(1.3f, 0.3f, 0.7f, 1.3f, 1.15f),
        [Arm.Cavalry] = new Spec(1.6f, 0.4f, 0.8f, 1.5f, 1.3f),
        [Arm.Musket] = new Spec(1f, 0.5f, 0.85f, 1.2f, 1.4f),
        [Arm.Rifle] = new Spec(1f, 0.5f, 0.85f, 1.5f, 1.8f),
        [Arm.Artillery] = new Spec(0.75f, 0.3f, 0.65f, 1.8f, 1.7f),
        [Arm.Mechanized] = new Spec(2f, 0.3f, 0.55f, 2.5f, 2.2f),
        [Arm.Tank] = new Spec(1.6f, 0.3f, 0.6f, 3.2f, 2.8f),
        [Arm.Helicopter] = new Spec(2.4f, 1f, 1f, 3.5f, 2.4f, true),
        [Arm.Fighter] = new Spec(3.2f, 1f, 1f, 4f, 2.6f, true),
        [Arm.Bomber] = new Spec(2.8f, 1f, 1f, 4.5f, 3f, true),
        [Arm.Militia] = new Spec(0.8f, 0.5f, 0.9f, 0.6f, 0.8f),
        [Arm.HeavyArtillery] = new Spec(0.6f, 0.25f, 0.55f, 2.2f, 2f),
    };

    // 换装费 = 换装后几年的军饷；换装后组织度损失；国库至少留几倍费用才换
    private const float RefitYears = 1f;
    private const float RefitOrgLoss = 25f;
    private const float RefitReserve = 2f;

    // 本文化眼下的成军编成(兵种, 权重)；每两秒(真实时间)重算一次
    private const float RefreshSeconds = 2f;
    private static readonly Dictionary<string, (float at, List<(Arm arm, int weight)> mix, int total)> Mixes = new();

    public static Arm Of(CorpsData corps)
    {
        if (corps == null) return Arm.Infantry;
        if (corps.militia) return Arm.Militia;
        // 兵种编号连续(0 到 HeavyArtillery)：同 Enum.IsDefined，不装箱、不走反射(行军、军饷每支军每帧都问)
        if (corps.arm >= 0 && corps.arm <= (int)Arm.HeavyArtillery) return (Arm)corps.arm;
        // 新成军(或旧存档第一次读到)：按本文化眼下的编成定下，之后不再自动变；建制列不了的换成编成里能列装的头一种
        Arm picked = Pick(corps);
        if (!FormationSystem.AllowsArm(corps, picked))
            foreach ((Arm arm, int _) in Mix(Culture(corps)).Item2)
                if (FormationSystem.AllowsArm(corps, arm))
                {
                    picked = arm;
                    break;
                }
        corps.arm = (int)picked;
        return picked;
    }

    private static Arm Pick(CorpsData corps)
    {
        var (_, mix, total) = Mix(Culture(corps));
        (mix, total) = Weigh(corps, mix, total);
        ulong hash = (ulong)corps.id * 11400714819323198485UL;
        // 君主兼领着草原这类共主之号(见 CoTitleSystem)：新成的军里有一份是从臣服诸部征来的骑兵；已经摩托化的不征
        float levy = CoTitleSystem.CavalryLevy(World.world?.kingdoms?.get(corps.kingdom_id));
        if (levy > 0f && !mix.Any(entry => entry.Item1 == Arm.Mechanized) && (hash >> 11) % 1000UL < (ulong)(levy * 1000f))
            return Arm.Cavalry;
        int roll = (int)((hash >> 33) % (ulong)total);
        foreach ((Arm arm, int weight) in mix)
        {
            if (roll < weight) return arm;
            roll -= weight;
        }
        return mix[0].Item1;
    }

    // 照本国缺什么、驻地什么地形、跟谁打挪一挪各兵种的分量(见 TroopRules.Want)。只看别的军已经定下的兵种，不替它们定
    private static (List<(Arm, int)> mix, int total) Weigh(CorpsData corps, List<(Arm arm, int weight)> mix, int total)
    {
        TroopRules rules = TroopRules.Config;
        Kingdom kingdom = World.world?.kingdoms?.get(corps.kingdom_id);
        if (!rules.use_pick || kingdom?.data == null) return (mix, total);
        Dictionary<string, float> own = Standing(new[] { kingdom }, corps), foes = Standing(Rivals(kingdom), null), plan = new();
        foreach ((Arm arm, int weight) in mix)
            plan[Class(arm)] = (plan.TryGetValue(Class(arm), out float had) ? had : 0f) + weight / (float)total;
        TileZone ground = CorpsSystem.Home(corps)?.getTile()?.zone ?? CorpsSystem.Zone(corps);
        string terrain = ground == null ? null : TerrainSystem.Of(ground).ToString();
        var result = new List<(Arm, int)>();
        int sum = 0;
        foreach ((Arm arm, int weight) in mix)
        {
            string kind = Class(arm);
            // 本国还没有别的军：没有缺不缺的
            float want = rules.Want(kind, plan[kind], own.Count == 0 ? plan[kind] : own.TryGetValue(kind, out float have) ? have : 0f,
                BattleRules.Config.Match(Kind(arm), terrain), foes);
            int scaled = Math.Max(1, (int)Math.Round(weight * 100f * want));
            result.Add((arm, scaled));
            sum += scaled;
        }
        return (result, sum);
    }

    // 跟谁打：交战的各国；太平时看接壤的
    private static IEnumerable<Kingdom> Rivals(Kingdom kingdom)
    {
        var result = new HashSet<Kingdom>();
        foreach (War war in kingdom.getWars())
        {
            if (war?.data == null || war.hasEnded()) continue;
            foreach (Kingdom other in war.getAttackers().Concat(war.getDefenders()))
                if (other?.data != null && !other.isRekt() && kingdom.isInWarWith(other)) result.Add(other);
        }
        if (result.Count > 0 || kingdom.cities == null) return result;
        foreach (City city in kingdom.cities)
        {
            if (city?.neighbours_kingdoms == null) continue;
            foreach (Kingdom other in city.neighbours_kingdoms)
                if (other?.data != null && !other.isRekt() && FrontSystem.Realm(other) != FrontSystem.Realm(kingdom)) result.Add(other);
        }
        return result;
    }

    private static Dictionary<string, float> Standing(IEnumerable<Kingdom> kingdoms, CorpsData except)
    {
        var men = new List<(string, float)>();
        foreach (Kingdom kingdom in kingdoms)
            foreach (CorpsData corps in CorpsSystem.Of(kingdom))
                if (corps != except && !corps.militia && corps.arm >= 0 && corps.arm <= (int)Arm.HeavyArtillery) men.Add((Class((Arm)corps.arm), corps.strength));
        return TroopRules.Shares(men);
    }

    private static string Culture(CorpsData corps)
    {
        Kingdom kingdom = World.world?.kingdoms?.get(corps.kingdom_id);
        return kingdom == null ? "" : TechnologySystem.GetCultureOf(kingdom) ?? "";
    }

    private static bool Has(string culture, string tech) =>
        !string.IsNullOrEmpty(culture) && TechnologySystem.IsActiveFor(culture) && TechnologySystem.HasTech(culture, tech);

    private static (float, List<(Arm, int)>, int) Mix(string culture)
    {
        float now = Time.unscaledTime;
        if (Mixes.TryGetValue(culture, out var cached) && now - cached.at < RefreshSeconds && now >= cached.at) return cached;
        var mix = new List<(Arm, int)>();
        bool rifles = Has(culture, "rifling");
        mix.Add((rifles ? Arm.Rifle : Arm.Infantry, rifles ? 40 : 45));
        if (!rifles) mix.Add((Has(culture, "matchlock") ? Arm.Musket : Arm.Archer, 25));
        if (Has(culture, "motorization")) mix.Add((Arm.Mechanized, 20));
        else if (Has(culture, "ironworking")) mix.Add((Arm.Cavalry, 20));
        else if (Has(culture, "bronze_casting")) mix.Add((Arm.Chariot, 15));
        if (Has(culture, HeavyCannonTech)) mix.Add((Arm.HeavyArtillery, 12));
        else if (Has(culture, "gunpowder")) mix.Add((Arm.Artillery, 12));
        if (Has(culture, "armored_warfare")) mix.Add((Arm.Tank, 20));
        // 飞机先于直升机(用户 2026-11-10 "现代政体……受限于机制的话优先完善机制"：1937 年开局各国打出来的是直升机)：
        // 航空(第 9 档，一战到二战)出战斗机、轰炸机，战略航空(第 10 档)才添直升机
        if (Has(culture, "aviation"))
        {
            mix.Add((Arm.Fighter, 10));
            mix.Add((Arm.Bomber, 6));
        }
        if (Has(culture, "strategic_aviation")) mix.Add((Arm.Helicopter, 8));
        int total = mix.Sum(entry => entry.Item2);
        var entry = (now, mix, Mathf.Max(1, total));
        Mixes[culture] = entry;
        return entry;
    }

    // 本文化的装备能把这一兵种换成什么(换不了返回原兵种)
    public static Arm Upgrade(Arm arm, string culture)
    {
        switch (arm)
        {
            case Arm.Infantry:
            case Arm.Archer:
            case Arm.Musket:
                if (Has(culture, "rifling")) return Arm.Rifle;
                return arm != Arm.Musket && Has(culture, "matchlock") ? Arm.Musket : arm;
            case Arm.Chariot:
            case Arm.Cavalry:
                if (Has(culture, "motorization")) return Arm.Mechanized;
                return arm == Arm.Chariot && Has(culture, "ironworking") ? Arm.Cavalry : arm;
            case Arm.Artillery:
                return Has(culture, HeavyCannonTech) ? Arm.HeavyArtillery : arm;
            default:
                return arm;
        }
    }

    // 换装要的物资(军械、硝石、钢、石油、橡胶)本国市场缺过一半就换不了(见 CommodityMarketSystem.CanEquip)
    public static Arm UpgradeOf(CorpsData corps)
    {
        if (corps == null || corps.militia) return Arm.Militia;
        Arm current = Of(corps), next = Upgrade(current, Culture(corps));
        if (next == current || !FormationSystem.AllowsArm(corps, next)) return current;
        Kingdom kingdom = World.world?.kingdoms?.get(corps.kingdom_id);
        return CommodityMarketSystem.CanEquip(kingdom, next.ToString()) ? next : current;
    }

    public static bool CanRefit(CorpsData corps) => corps != null && !corps.militia && UpgradeOf(corps) != Of(corps);

    public static int RefitCost(CorpsData corps)
    {
        if (!CanRefit(corps)) return 0;
        double annual = CityStabilityRules.CorpsAnnual(Mathf.Max(0f, corps.strength) * Upkeep(UpgradeOf(corps)), false);
        return (int)Math.Min(int.MaxValue, Math.Ceiling(annual * RefitYears));
    }

    // 换装：从本国国库出钱；钱不够不换
    public static bool Refit(Kingdom kingdom, CorpsData corps)
    {
        if (kingdom?.data == null || kingdom.isRekt() || !CanRefit(corps)) return false;
        int cost = RefitCost(corps);
        if (kingdom.GetMoney() < cost) return false;
        Arm target = UpgradeOf(corps);
        if (cost > 0) kingdom.SubMoney(cost, TreasuryCategory.Military);
        corps.arm = (int)target;
        corps.org = Mathf.Max(0f, corps.org - RefitOrgLoss);
        FrontSystem.Log(kingdom, string.Format(LM.Get("corps_log_refit"), CorpsSystem.Name(corps), Name(target),
            MoneyDisplay.Format(cost)));
        return true;
    }

    // 每月：视财力换装一支，前线的军优先，其次兵多的(骑士团的军由骑士团自己管)
    public static void Monthly(Kingdom kingdom, List<CorpsData> list)
    {
        if (kingdom?.data == null || list == null || list.Count == 0) return;
        CorpsData pick = list.Where(corps => corps != null && corps.order_id < 0 && !corps.embarked && CanRefit(corps))
            .OrderByDescending(corps => corps.task is "attack" or "defend")
            .ThenByDescending(corps => corps.strength).FirstOrDefault();
        if (pick == null || kingdom.GetMoney() < RefitCost(pick) * RefitReserve) return;
        Refit(kingdom, pick);
    }

    public static float Speed(Arm arm) => Specs[arm].Speed;

    // 地形相性分的几类(见 BattleRules.match)；民兵、火炮、飞机不分地形
    public static string Kind(CorpsData corps) => corps == null || corps.militia ? null : Kind(Of(corps));

    // 配伍、相克分的几类(见 TroopRules)：骑兵与装甲分开，火炮、飞机、义军各自一类
    public static string Class(CorpsData corps) => corps == null ? null : corps.militia ? "rabble" : Class(Of(corps));

    public static string Class(Arm arm) => arm switch
    {
        Arm.Cavalry or Arm.Chariot => "horse",
        Arm.Mechanized or Arm.Tank => "armor",
        Arm.Archer => "missile",
        Arm.Artillery or Arm.HeavyArtillery => "guns",
        Arm.Helicopter or Arm.Fighter or Arm.Bomber => "air",
        Arm.Militia => "rabble",
        _ => "foot"
    };

    private static string Kind(Arm arm) => arm switch
    {
        Arm.Cavalry or Arm.Chariot or Arm.Mechanized or Arm.Tank => "mounted",
        Arm.Infantry or Arm.Musket or Arm.Rifle => "foot",
        Arm.Archer => "missile",
        _ => null
    };

    // 破城：重炮营(红夷大炮)攻城
    public static bool Breaches(CorpsData corps) => corps != null && !corps.militia && Of(corps) == Arm.HeavyArtillery;

    // 山地、沼泽、丛林里剩几成速度
    public static float Rough(Arm arm) => Specs[arm].Rough;

    // 离开道路剩几成速度(见 RoadNetwork)；寻路时路外每块的代价是它的倒数
    public static float OffRoad(Arm arm) => Specs[arm].OffRoad;

    public static bool Flies(Arm arm) => Specs[arm].Flies;

    public static bool Flies(CorpsData corps) => Flies(Of(corps));

    // 军饷倍数(见 CorpsSystem.PayUpkeep)
    public static float Upkeep(Arm arm) => Specs[arm].Upkeep;

    // 战力倍数(纯净地图模式，见 FrontSystem.Firepower)
    public static float Power(Arm arm) => Specs[arm].Power;

    public static string Name(Arm arm) => LM.Get("corps_arm_" + arm.ToString().ToLowerInvariant());

    // 兵牌图标(Tools/IconForge/ship_forge.py 的 ARMS)
    public static string IconPath(Arm arm) => "ui/icons/corps/arm_" + arm.ToString().ToLowerInvariant();

    // 科技窗口：这项技术让本文化新成军时可以有哪些兵种
    public static IEnumerable<Arm> UnlockedBy(string techId)
    {
        switch (techId)
        {
            case "bronze_casting": yield return Arm.Chariot; break;
            case "ironworking": yield return Arm.Cavalry; break;
            case "matchlock": yield return Arm.Musket; break;
            case "rifling": yield return Arm.Rifle; break;
            case "gunpowder": yield return Arm.Artillery; break;
            case HeavyCannonTech: yield return Arm.HeavyArtillery; break;
            case "motorization": yield return Arm.Mechanized; break;
            case "armored_warfare": yield return Arm.Tank; break;
            case "aviation":
                yield return Arm.Fighter;
                yield return Arm.Bomber;
                break;
            case "strategic_aviation": yield return Arm.Helicopter; break;
        }
    }

    public static void ResetWorldState() => Mixes.Clear();
}
