using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 就近出兵与远征的数值与算法(根目录 ExpeditionRules.json)。算法只认数，不碰世界对象；用在哪里见 ExpeditionSystem
public sealed class ExpeditionRules
{
    // 离战线多少地块以内算近处：照国土大小折算(各城离都城平均多远的几成)，各有上下限
    public float near_share = 0.8f, near_least = 8f, near_zones = 20f;
    // 近处凑不够：每打一个月往外扩几块
    public float grow = 4f;
    // 一路的兵凑到守军几倍就不再添；再弱的守军也按这么多人备
    public float enough = 2.5f, least = 300f;
    // 远处一支军还不到缺口的几成：太小，不必跑一趟
    public float corps_share = 0.08f;
    // 离目标超过这么多块算远路：挑目标时每多一块扣几分(近处的扣分照旧)
    public float far_zones = 16f, far_weight = 0.08f;
    // 会合：离集结地几块以内算到了；到齐几成就开拔；最多等几个月
    public float muster_zones = 2f, muster_share = 0.7f;
    public int muster_months = 10;
    // 这一路的兵还没凑够、远处还有人可叫：在会合地最多等几个月，凑成大军再走
    public int gather_months = 5;
    // 开到离目标几块以内算到了前线，各自分派；走了这么多个月还没到的解散
    public float arrive_zones = 10f;
    public int march_months = 24;
    // 对方举国之兵到我方几成算大国：正在打别的仗也要先在边境集结(见 WarMuster)
    public float great_share = 0.5f;

    // spread 各城离都城平均多少地块
    public float Near(float spread) => Math.Max(near_least, Math.Min(near_zones, spread * near_share));

    // 这个月叫到多远。urgent(都城告急、举国总动员)不限；近处一支军也没有的，从最近的一支(nearest)起算
    public float Radius(float near, int months, bool urgent, bool empty, float nearest) =>
        urgent ? float.MaxValue : Math.Max(near, empty ? nearest : 0f) + grow * Math.Max(0, months);

    // 这一路还缺多少人：close 近处的兵，coming 已经点了名在路上的
    public float Gap(float held, float close, float coming) => Math.Max(0f, Math.Max(least, held * enough) - close - coming);

    public bool Worth(float corps, float gap) => corps >= gap * corps_share;

    // 够数了：远处的军不再加
    public bool Filled(float sent, float held) => sent >= Math.Max(least, held * enough);

    public float Penalty(float distance) => Math.Max(0f, distance - far_zones) * far_weight;

    // 开不开拔。lacking 兵还没凑够、还有人可叫：接着等。凑齐了的，只有一支不必等，一个也没到的接着等
    public bool Departs(int corps, float arrived, float total, int months, bool lacking) =>
        !(lacking && months < gather_months) && (corps == 1 || arrived >= 1f && (arrived >= total * muster_share || months >= muster_months));

    public const string FileName = "ExpeditionRules.json";
    private static ExpeditionRules _config;

    public static ExpeditionRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<ExpeditionRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][远征] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new ExpeditionRules();
        }
    }
}
