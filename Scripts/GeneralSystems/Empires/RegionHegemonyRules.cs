using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 区域霸业的数值与判定(根目录 RegionHegemonyRules.json，流程见 UnificationSystem.Hegemony)。算法只认数，不碰世界对象
public sealed class RegionHegemonyRules
{
    public bool enabled = true;
    // 只有有统一倾向的文化(华夏这类，见 UnificationDrive)出霸主
    public bool drive_only = true;
    // 称雄：至少几城；起家那片同系法理的城里占几成，或占得少些(low_share 起)但国力是这片里别家最强者的几倍
    public int min_cities = 3;
    public float rise_share = 0.3f, low_share = 0.15f, rise_power = 1.5f;
    // 失势：霸域里占不到几成，或城不到 min_cities
    public float fall_share = 0.12f;
    // 霸域外扩：起家那片占到几成，霸域扩到手里各块的同系；统一者占了几成的法理不算霸域(那是统一者的地盘)
    public float grow_share = 0.6f, unifier_share = 0.34f;
    // 一个天下至多几家霸主；同时几场兼并之战(霸域占到 second_war_share 加一场)；兼并之战战线推进快几成
    public int max_per_realm = 4, max_wars = 1;
    public float second_war_share = 0.5f, push = 1.3f;
    // 收小国：对方不过几城的不占上面的场数，另外至多同时几场；别人打过来的仗也不挡着收小国
    public int small_cities = 2, small_wars = 2;
    // 霸域里一两城的小国望风归附：至多几城、正规军不到霸主几成、每年的机会
    public int submit_max_cities = 2;
    public float submit_ratio = 0.2f, submit_chance = 0.15f;
    // 霸域一年至多再算几块法理的同系(大国手里法理多，同系一年只补这几块，余下的明年接着补)
    public int grow_titles_per_year = 8;

    // share：起家那片同系法理里占几成；second：这片里别家最强的国力
    public bool Rises(int cities, float share, double power, double second) =>
        enabled && cities >= min_cities && (share >= rise_share || share >= low_share && power >= second * rise_power);

    public bool Falls(int cities, float share) => !enabled || cities < min_cities || share < fall_share;

    public bool Grows(float originShare) => originShare >= grow_share;

    // 统一者占到这么多的法理不归霸域
    public bool UnifierTurf(float unifierShare) => unifierShare >= unifier_share;

    public int Wars(float sphereShare) => max_wars + (sphereShare >= second_war_share ? 1 : 0);

    public bool Small(int cities) => cities <= small_cities;

    // 还能不能再开一场兼并之战：打大国只看大国的场数，收小国另有名额
    public bool MayOpen(bool small, int bigWars, int smallWars, float sphereShare) =>
        small ? smallWars < small_wars : bigWars < Wars(sphereShare);

    public bool MaySubmit(int cities, float strength, float ours) => cities <= submit_max_cities && ours > 0f && strength <= ours * submit_ratio;

    public const string FileName = "RegionHegemonyRules.json";
    private static RegionHegemonyRules _config;

    public static RegionHegemonyRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<RegionHegemonyRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][区域霸业] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new RegionHegemonyRules();
        }
    }
}
