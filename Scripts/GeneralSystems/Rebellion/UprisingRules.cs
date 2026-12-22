using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 末世民变怎么起、怎么收(用户 2026-12-19 "藩镇割据阶段各个节度使军府还是会出现大量的农民起义导致地图很乱"，
// 又说"不加帝国的负面加成又没法模拟王朝末年起义"，问答选四条全做)：民变名额照旧按王朝积弊算，只改落点与收场。
// 数值在根目录 UprisingRules.json；算法只认数，不碰世界对象(见 LateUprisings)
public sealed class UprisingRules
{
    // 几座城以上的世袭军府算强镇
    public int strong_cities = 4;
    // 军府的城吃帝国苛政忠诚惩罚的几成：强镇、弱镇
    public float garrison_burden = 0.4f, weak_burden = 0.8f;
    // 挑起事之城时(按忠诚由低到高)，军府的城忠诚另加这么多，排到后面：强镇、弱镇
    public float garrison_bias = 40f, weak_bias = 15f;
    // 轮到军府境内起事，当场镇压下去的机会：强镇、弱镇；镇下去的里头招安收编的几成
    public float suppress_strong = 0.6f, suppress_weak = 0.25f, pacify_share = 0.5f;
    // 新起的民变离已有的民变军多近(城心相距几格)就投过去，不另立
    public float merge_tiles = 90f;
    // 民变军满几年、至多几座城算久不成事：散了，或归附近旁的大股；每个帝国每年至多收拾几股
    public int fade_years = 3, petty_cities = 2, tidy_most = 6;
    // 起义起家的国家归入帝国(或自己称帝)后，起事满几年境内才又会爆起义(见 RisenRealms)
    public int quiet_years = 60;
    // 没归入帝国的国家各记各的积弊(见 RealmStrain)，没攒到危机线不爆民间起义；这是涨得快慢(王朝积弊全速时的几倍)、立国头几年不涨
    public float realm_strain_pace = 2f;
    public int realm_strain_grace_years = 10;
    // 起义起家、停了战还只有一两座城(petty_cities)的独立小国，起事满几年算不成气候，每年有机会举国并入接壤的强国
    // (见 SmallStateSubmissionSystem)：强国至少几城、占它陆上边界几成、国力是它几倍；每年的机会；一家强国一年至多收几个
    public int settle_years = 5, lord_cities = 4, settle_most = 2;
    public float lord_share = 0.15f, lord_power = 3f, settle_chance = 0.2f;

    // 流寇与坐寇(用户 2026-12-22，见 RovingBands)：民间起义先流窜，至多据 roving_hold 座城，多了弃离大军最远的；只管华夏一线
    public bool roving_enabled = true, roving_huaxia_only = true;
    public int roving_hold = 3;
    // 打下一座城：抄走城库几成钱、几成存粮，裹挟几成百姓入伍；弃城时再搜走几成存粮
    public float roving_sack_money = 0.3f, roving_sack_food = 0.5f, roving_press = 0.04f, roving_strip_food = 0.5f;
    // 据着的城全被围：每月突围的机会、突围折损几成兵；去的城守军不过本军几成才打得下；一伙至多突围几回
    public float roving_breakout_chance = 0.5f, roving_breakout_loss = 0.3f, roving_breakout_weak = 0.6f;
    public int roving_breakouts = 6;
    // 转坐寇：打下大城(都城、法理首府、户数在天下前 settle_big_top 的城)且兵力到朝廷正规军的 settle_army_share；或流窜满 roving_max_years 年
    public float settle_army_share = 0.4f, settle_big_top = 0.1f;
    public int roving_max_years = 12;
    // 收税：流窜时只收几成；坐定后头几年只收几成(追赃助饷，田赋收不上来)
    public float roving_tax = 0.2f, settled_tax = 0.4f;
    public int settled_tax_years = 10;

    public float BurdenShare(bool garrison, bool strong) => !garrison ? 1f : strong ? garrison_burden : weak_burden;

    public float Bias(bool garrison, bool strong) => !garrison ? 0f : strong ? garrison_bias : weak_bias;

    public float SuppressChance(bool garrison, bool strong) => !garrison ? 0f : strong ? suppress_strong : suppress_weak;

    public bool Fades(int cities, int years) => cities > 0 && cities <= petty_cities && years >= fade_years;

    // 境内爆不爆民间起义：归了帝国的照帝国的规矩，只是起义起家的头 quiet_years 年不爆；没归入帝国的看本国积弊过没过危机线
    public bool Quiet(bool rose, bool inEmpire, int years, bool strained) => inEmpire ? rose && years < quiet_years : !strained;

    public bool Settles(int cities, int years) => cities > 0 && cities <= petty_cities && years >= settle_years;

    public bool Takes(int lordCities, float share, double lordPower, double ownPower) =>
        lordCities >= lord_cities && share >= lord_share && lordPower >= ownPower * lord_power;

    public bool Near(float distance) => distance <= merge_tiles;
    // 户数比这座城多的有 above 座、天下共 total 座：算不算大城
    public bool BigCity(bool capital, int above, int total) => capital || total > 0 && above < Math.Max(1f, total * settle_big_top);
    // 流寇坐下来：打下的大城还握着、兵力够朝廷正规军的几成；或流窜够年头
    public bool Settles(bool holdsBig, float army, float court, int years) =>
        years >= roving_max_years || holdsBig && army >= court * settle_army_share;
    // 收税几成：流窜中、坐定后头几年
    public float TaxFactor(bool roving, int settledYears) =>
        roving ? roving_tax : settledYears >= 0 && settledYears < settled_tax_years ? settled_tax : 1f;
    // 能不能突围到这座城：守军不过本军几成
    public bool BreaksInto(float defenders, float army) => army >= 1f && defenders <= army * roving_breakout_weak;

    public const string FileName = "UprisingRules.json";
    private static UprisingRules _config;

    public static UprisingRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<UprisingRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][民变] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new UprisingRules();
        }
    }
}
