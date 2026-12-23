using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 帝国里各省(行政区)之间孤悬的城怎么并(见 ProvinceExclaves)。数值在根目录 ProvinceRules.json
public sealed class ProvinceRules
{
    // 被几个省夹着、不止一家围着的小块：一共不过这么多块地的，并进挨得最多的那个省；再大的不动
    public int tiny_exclave_zones = 2;

    // 开局之后每个帝国每年至多并几片(开局那一回不限)，免得版图一夜大变
    public int yearly_folds = 2;

    // 一国隔在别国境内的飞地：四邻的陆地有这么多是同一家的，就算被它围死，整片划给它(见 ExclaveMaintenanceSystem)
    public float enclosed_share = 0.9f;

    // 与本土隔断的一片当场怎么定(见 RealmContinuity)：不过这么多座城的归接壤的一家，更大的自立
    public int merge_cities = 3;
    // 挑接壤的一家时，交战的敌国按几倍接壤算
    public float foe_weight = 1.5f;
    // 还在打仗时，大片的隔断满几个月才自立
    public int large_months = 6;
    // 还在打仗时，有港口没被封锁的(滩头)守几个月
    public int port_months = 12;
    // 都城困在小片里：别处的城有它这么多倍就迁都过去
    public float capital_shift = 3f;

    public const string FileName = "ProvinceRules.json";
    private static ProvinceRules _config;

    public static ProvinceRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<ProvinceRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][行政区] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new ProvinceRules();
        }
    }
}
