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

    public float BurdenShare(bool garrison, bool strong) => !garrison ? 1f : strong ? garrison_burden : weak_burden;

    public float Bias(bool garrison, bool strong) => !garrison ? 0f : strong ? garrison_bias : weak_bias;

    public float SuppressChance(bool garrison, bool strong) => !garrison ? 0f : strong ? suppress_strong : suppress_weak;

    public bool Fades(int cities, int years) => cities > 0 && cities <= petty_cities && years >= fade_years;

    public bool Near(float distance) => distance <= merge_tiles;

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
