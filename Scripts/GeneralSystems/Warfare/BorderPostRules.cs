using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 边镇的数值与算法(根目录 BorderPostRules.json)。算法只认数，不碰世界对象；用在哪里见 BorderPostSystem
public sealed class BorderPostRules
{
    // 边患(见 FrontSystem.BorderThreat，寻常邻国 1.5~3)到多少的城立镇；落到多少、连着几年才撤镇
    public float post_threat = 2.5f, lift_threat = 1.6f, lift_years = 5f;
    // 一国至多几镇；至多占得开身的军几成
    public int max_posts = 4;
    public float post_share = 0.5f;
    // 草原警报(0~1，见 SteppeRules.Menace)响满时：边患添多少、平时多征几成兵源
    public float steppe_threat = 2f, alarm_pool = 0.1f;
    // 警报到多少，中央往成员国的边城增兵；拨几成的军、至多几支
    public float alarm_from = 0.4f, alarm_send = 0.34f;
    public int alarm_most = 2;
    // 警报到多少，跟别国打仗时边镇的军也不抽走
    public float hold_from = 0.6f;
    // 屯田：几年垦成；垦成后省几成军饷、几成口粮；跋扈满百时统领截下几成屯田所出
    public float farm_years = 5f, farm_pay = 0.5f, farm_ration = 0.6f, farm_skim = 0.6f;
    // 跋扈(0~100)一年涨多少：统领在镇几年才涨足；底数、屯田自给、兵占全国的比例、野心、欠饷。君上压得住的部分另减
    public float clout_years = 8f, clout_base = 2f, clout_farm = 3f, clout_share = 12f, clout_ambition = 4f, clout_arrears = 6f;
    // 撤了镇的一年退多少；换了统领、被调离后各剩几成
    public float clout_fade = 10f, clout_inherit = 0.4f, clout_rotated = 0.3f;
    // 朝廷调离：跋扈到多少起，一年多大机会(底数 + 君上压得住的 × rotate_grip)
    public float rotate_from = 40f, rotate_base = 0.05f, rotate_grip = 0.03f;
    // 到多少不奉调；到多少自己会反，兵力至少是朝廷余下兵力的几成，一年多大机会
    public float refuse_from = 70f, rebel_from = 85f, rebel_ratio = 0.25f, rebel_chance = 0.25f;
    // 起兵时邻城跟着走的机会、至多几座
    public float follow_base = 0.2f, follow_clout = 0.4f;
    public int follow_most = 3;
    // 关城的废墟重修(见 RuralSettlementSystem.RepairForts)：毁了几年以后、一年多大机会，边城的(border)与腹地的分开；每级花多少
    public float fort_border_years = 2f, fort_border_chance = 0.4f, fort_years = 5f, fort_chance = 0.2f;
    public int fort_cost = 60;

    // 立几镇：corps 得开身的军数，sites 够格的边城数。只有一支军的不立
    public int Posts(int corps, int sites) =>
        corps < 2 || sites <= 0 ? 0 : Math.Min(Math.Min(max_posts, sites), Math.Max(1, (int)(corps * post_share)));

    // 立了的镇还留得住几座：战时军多立得多，太平裁了军也不跟着撤，只要还剩一支机动的。
    // 以前也按 Posts 算，一停战就撤、一开战又立(2026-12-22 三局二十年里撤了 26 回)
    public int Keeps(int corps) => Math.Max(0, Math.Min(max_posts, corps - 1));

    // 中央往边上增几支：留一支看家
    public int Sent(int corps, float alarm) =>
        alarm < alarm_from || corps < 2 ? 0 : Math.Min(Math.Min(alarm_most, corps - 1), Math.Max(1, (int)(corps * alarm_send)));

    // 镇城在都城哪一方：dx 向东、dy 向北差几块
    public static string Side(int dx, int dy) => Math.Abs(dy) >= Math.Abs(dx) ? dy >= 0 ? "north" : "south" : dx >= 0 ? "east" : "west";

    // 屯田垦成几成
    public float Farm(float years) => Clamp(years / Math.Max(0.1f, farm_years));

    // 军饷发几成：屯田省下的，跋扈的统领自己截下一截
    public float Pay(float years, float clout) => 1f - Clamp(farm_pay) * Farm(years) * (1f - Clamp(farm_skim) * Clamp(clout / 100f));

    // 口粮要从别处运几成
    public float Ration(float years) => 1f - Clamp(farm_ration) * Farm(years);

    // 一年跋扈涨多少(可为负)：years 统领在镇几年，farm 屯田垦成几成，share 本镇兵占全国几成，arrears 欠饷几成，
    // grip 君上压得住多少(见 CommandAreaSystem.Grip)
    public float Growth(float years, float farm, float share, bool ambitious, float arrears, float grip) =>
        (clout_base + clout_farm * Clamp(farm) + clout_share * Clamp(share) + (ambitious ? clout_ambition : 0f) + clout_arrears * Clamp(arrears)) *
        Clamp(years / Math.Max(0.1f, clout_years)) - grip;

    public float RotateChance(float clout, float grip) => clout < rotate_from ? 0f : Clamp(rotate_base + grip * rotate_grip);

    // 调离时拒命起兵的机会：跋扈越深、兵越多于朝廷余下的越敢抗
    public float Resist(float clout, float own, float rest, bool ambitious) =>
        Clamp(clout / 100f * Math.Min(1.5f, own / Math.Max(1f, rest)) * (ambitious ? 1.4f : 1f));

    public bool Refuses(float clout) => clout >= refuse_from;

    // 朝廷正打着仗，兵力差一半也敢反
    public bool MayRebel(float clout, float own, float rest, bool busy) => clout >= rebel_from && own >= rest * rebel_ratio * (busy ? 0.5f : 1f);

    public float Follow(float clout) => Clamp(follow_base + follow_clout * clout / 100f);

    // 毁了 years 年的关城这个月动不动工(roll 0~1)
    public bool FortDue(bool border, float years, float roll) =>
        years >= (border ? fort_border_years : fort_years) && roll < (border ? fort_border_chance : fort_chance) / 12f;

    // 重修一座关城花多少：level 1~3
    public int FortCost(int level) => fort_cost * Math.Max(1, Math.Min(3, level));

    private static float Clamp(float value) => Math.Max(0f, Math.Min(1f, value));

    public const string FileName = "BorderPostRules.json";
    private static BorderPostRules _config;

    public static BorderPostRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<BorderPostRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][边镇] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new BorderPostRules();
        }
    }
}
