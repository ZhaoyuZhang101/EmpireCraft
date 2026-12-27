using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方几种文化之间的关系(根目录 WesternSphereRules.json)：东西教会各有所归、两边争罗马正统、日耳曼人向东拓殖。
// 只认数，不碰世界对象；用在哪里见 WesternSpheres
public sealed class WesternSphereRules
{
    // 教会大分裂：东边文化的帝国每年多几分机会另立正教会，西边文化的只剩几成
    public float schism_east = 0.02f, schism_west = 0.3f;
    // 分裂时随不随：东边文化的多几分，西边文化的少几分
    public float follow_east = 0.3f, follow_west = 0.4f;
    // 平日改宗：自己这一边的教会拉力几倍、另一边的几倍
    public float own_church_pull = 4f, other_church_pull = 0.25f;
    // 东西两位罗马皇帝互不承认，好感减多少；结了盟的减多少
    public int rome_rivalry = 40, rome_rivalry_allied = 15;
    // 东迁：本国的斯拉夫城每年几成机会迁入，斯拉夫君主自己招徕的几成
    public float settle_own_yearly = 0.5f, settle_invited_yearly = 0.1f;
    // 一回迁多少：至多源城平民的几成、当地人口的几成
    public float settle_source_share = 0.02f, settle_target_share = 0.08f;
    // 当地日耳曼人占到百分之几就不再迁；源城平民不足多少不迁
    public float settle_own_until = 70f, settle_invited_until = 30f, settle_min_source = 400f;

    // 归哪边：1 东、-1 西、0 不是西方这几种文化
    public static int Lean(string culture) => culture switch
    {
        "Hellenic" or "Slavonic" => 1,
        "Roma" or "Germanic" or "Frankish" or "Viking" => -1,
        _ => 0
    };

    public float SchismChance(float chance, int lean) => lean > 0 ? chance + schism_east : lean < 0 ? chance * schism_west : chance;

    public float FollowChance(float chance, int lean) => lean > 0 ? chance + follow_east : lean < 0 ? chance - follow_west : chance;

    // easternChurch：要改奉的是皇帝兼管的正教会；papal：是奉教廷的
    public float ChurchPull(int lean, bool easternChurch, bool papal)
    {
        if (lean == 0 || !easternChurch && !papal) return 1f;
        return easternChurch == lean > 0 ? own_church_pull : other_church_pull;
    }

    public int Rivalry(bool east, bool west, bool otherEast, bool otherWest, bool allied) =>
        east && otherWest || west && otherEast ? -(allied ? rome_rivalry_allied : rome_rivalry) : 0;

    // 这一年迁多少人；0 = 不迁
    public float Settlers(bool own, float sourceCivilians, float targetPeople, float germanShare) =>
        sourceCivilians < settle_min_source || germanShare >= (own ? settle_own_until : settle_invited_until)
            ? 0f
            : Math.Min(sourceCivilians * settle_source_share, targetPeople * settle_target_share);

    public const string FileName = "WesternSphereRules.json";
    private static WesternSphereRules _config;

    public static WesternSphereRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<WesternSphereRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][西方] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new WesternSphereRules();
        }
    }
}
