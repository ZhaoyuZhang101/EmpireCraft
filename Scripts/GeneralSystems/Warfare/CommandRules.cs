using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 军队归并与都督区的数值、算法(根目录 CommandRules.json)。算法只认数，不碰世界对象。
// 残军合并、小国平时不养军见 CorpsSystem，驻防大营见 FrontSystem.Stations，附编见 CorpsAttachment，都督区见 CommandAreaSystem
public sealed class CommandRules
{
    // 残军：不足这么多人，且不到满编的几成
    public float remnant_men = 1000f, remnant_fill = 0.5f;
    // 一支军至多收编几支残军的兵额
    public int max_absorbed = 3;
    // 几支军屯一座大营；边患到多少的城才立营
    public int camp_corps = 3;
    public float camp_threat = 1f;
    // 帝国合营：成员国不足这么多人的军附编到大军；大军至少是它的几倍、至多隔多少地块
    public float attach_men = 1000f, attach_ratio = 1f, attach_reach = 24f;
    // 平时不养军的小国：至多几座城；仗打完几个月才散
    public int levy_cities = 3, levy_linger_months = 6;
    // 远景藏起的小兵牌：人数上限；且不到眼前最大一块的几成
    // (用户 2026-12-23 嫌图标多，太平的放宽到三千，交战的仍是一千)
    public float counter_hide_men = 3000f, counter_hide_share = 0.15f;
    // 远看(用户 2026-12-19 嫌打仗时满屏兵牌)：交战中的兵牌不到眼前最大一块的几成也藏；拉到最远屏上至多留几块(大的先留)
    public float counter_war_hide_share = 0.06f, counter_war_hide_men = 1000f;
    public int counter_far_most = 16;
    // 军团行军路径(见 CorpsRoutes)：一块兵牌至多画几路、屏上至多几条(兵多的先留)
    public int arrow_headings = 2, arrow_most = 32;
    // 都督区：哪些政体有；边患多大、每年多大机会加授；管几国；几个成员国容一区
    public List<string> regimes = new();
    public float grant_threat = 1.5f, grant_chance = 0.12f;
    public int area_min_members = 2, area_max_members = 4, kingdoms_per_area = 6;
    // 跋扈(0~100)每年涨多少：底数、兵占全国的比例、野心、欠饷
    public float defiance_base = 2f, defiance_troops = 12f, defiance_ambition = 4f, defiance_arrears = 6f;
    // 到多少：身后由本镇自立留后、不奉诏、朝廷想削、起兵
    // 君上一年压得住多少，按君主贤愚；幼主、被挟制的压不住
    public Dictionary<string, float> grip = new();
    // 减镇时一下涨多少
    public float trim_anger = 8f;
    public float defiance_inherit = 45f, refuse_from = 70f, trim_from = 40f, rebel_from = 85f;
    // 起兵要的兵力(对中央之比)、每年的机会；属镇跟着走的机会
    public float rebel_ratio = 0.6f, rebel_chance = 0.25f, follow_base = 0.35f, follow_defiance = 0.6f;
    // 都督天下：每年给权臣添多少专权进度；兵占全国几成以上算兵权在握
    public int supreme_progress = 4;
    public float supreme_share = 0.6f;

    public bool Remnant(float strength, float full) => strength < remnant_men && strength < full * remnant_fill;

    // 这座军镇该编几支军：被收编掉的那几支不再另征(兵额归收编它们的那支)
    public static int Wanted(int wanted, int absorbed) => wanted <= 0 ? 0 : Math.Max(1, wanted - Math.Max(0, absorbed));

    // 开几座大营：一座屯 camp_corps 支，不超过可立营的城数
    public int Camps(int corps, int sites) =>
        corps <= 0 || sites <= 0 ? 0 : Math.Min(sites, (corps + Math.Max(1, camp_corps) - 1) / Math.Max(1, camp_corps));

    // 各军分到第几座营：原来就在哪座营、那座还没满的不动，其余补到军最少的营(一样少的取靠前的)。at 没在营里的为 -1
    public static int[] Place(IReadOnlyList<int> at, int camps)
    {
        var result = new int[at.Count];
        if (camps <= 0) return result;
        int cap = (at.Count + camps - 1) / camps;
        var load = new int[camps];
        for (int i = 0; i < at.Count; i++)
        {
            result[i] = -1;
            if (at[i] < 0 || at[i] >= camps || load[at[i]] >= cap) continue;
            result[i] = at[i];
            load[at[i]]++;
        }
        for (int i = 0; i < at.Count; i++)
        {
            if (result[i] >= 0) continue;
            int best = 0;
            for (int camp = 1; camp < camps; camp++)
                if (load[camp] < load[best]) best = camp;
            result[i] = best;
            load[best]++;
        }
        return result;
    }

    public bool Attaches(float small, float host, float distance) =>
        small >= 1f && small < attach_men && host > small * attach_ratio && distance <= attach_reach;

    // 独立小国平时养不养军：近代国家照养。months 距上回打仗(备战)几个月
    public bool Dormant(int cities, bool standing, int months) => cities <= levy_cities && !standing && months >= levy_linger_months;

    // 兵牌远看藏不藏：far 镜头远近(0~1)，strongest 眼前最大一块的兵力
    public bool Hides(float strength, float strongest, float far) =>
        far > 0f && strength < Math.Min(counter_hide_men, strongest * counter_hide_share) * Math.Min(1f, far * 2f);

    // 交战中的兵牌远看藏不藏：门槛比太平的低(只藏零头)，拉到一半远才开始
    public bool HidesAtWar(float strength, float strongest, float far) =>
        far > 0.5f && strength < Math.Min(counter_war_hide_men, strongest * counter_war_hide_share) * Math.Min(1f, (far - 0.5f) * 2f);

    // 屏上至多几块兵牌：far 0.5 以内不限；过了一半从四倍 counter_far_most 收到最远的一倍
    public int FarMost(float far)
    {
        if (far <= 0.5f || counter_far_most <= 0) return int.MaxValue;
        float t = Math.Min(1f, (far - 0.5f) * 2f);
        return (int)Math.Round(counter_far_most * (4f - 3f * t));
    }

    public int AreaLimit(int kingdoms) => Math.Max(1, kingdoms / Math.Max(1, kingdoms_per_area));

    // 一年跋扈涨多少(可为负)。share 本区兵占全国几成；grip 君上压得住多少(见 Grip)；arrears 欠饷几成
    public float Defiance(float share, bool ambitious, float arrears, float grip) =>
        defiance_base + defiance_troops * Clamp(share) + (ambitious ? defiance_ambition : 0f) + defiance_arrears * Clamp(arrears) - grip;

    // 削权时拒命的机会：跋扈越深、兵越多于中央越敢抗
    public float Resist(float defiance, float own, float centre, bool ambitious) =>
        Clamp(defiance / 100f * Math.Min(1.5f, own / Math.Max(1f, centre)) * (ambitious ? 1.4f : 1f));

    public bool MayRebel(float defiance, float own, float centre) => defiance >= rebel_from && own >= centre * rebel_ratio;

    public float Follow(float defiance) => Clamp(follow_base + follow_defiance * defiance / 100f);

    private static float Clamp(float value) => Math.Max(0f, Math.Min(1f, value));

    public const string FileName = "CommandRules.json";
    private static CommandRules _config;

    public static CommandRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<CommandRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][都督] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new CommandRules();
        }
    }
}
