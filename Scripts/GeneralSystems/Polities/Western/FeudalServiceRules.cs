using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 封臣服役的算术(根目录 FeudalServiceRules.json)，只认数，不碰世界对象。用在 FeudalService
public sealed class FeudalServiceRules
{
    // 服役到哪一步：没在征召、应召在营、领饷留营、期满回家
    public const int None = 0, Serving = 1, Staying = 2, Home = 3;
    // 一家伯爵的表态(带自己旗号来的也是应召)
    public const int Came = 1, Paid = 2, Refused = 3, Bannered = 4;

    public bool enabled = true;
    // 打着仗的月份满几个月回家、付饷再留几个月、歇几个月再征；圣战与雄主亲征的期限乘几倍
    public int serve_months = 3, stay_months = 6, rest_months = 9;
    public float cause_factor = 2f;
    // 随宗主出征的附庸国，期满后都城还留几成兵
    public float crown_keep = 0.3f;
    // 抗命的机会：王权每低于 refuse_power 一点加一分，私兵、路远另加，至多 refuse_most
    public float refuse_power = 60f, refuse_private = 0.4f, refuse_far = 0.3f, refuse_most = 0.5f;
    // 有了封建契约、王权到这里，付得起的伯爵肯交钱免役的机会
    public float pay_power = 45f, pay_chance = 0.4f;
    // 免役钱按省下那些兵军饷的几成；留营的饷另加几成
    public float scutage_share = 0.8f, stay_pay = 0.5f;
    // 战后：王权到这里就追究，削几成私兵；不到的，抗命者私兵更多、王权再跌
    public float punish_power = 55f, punish_private = 0.15f, defy_private = 0.05f, defy_power = 3f;
    // 城主的私兵守不守自己的城，一个人顶几成兵(见 FrontSystem.Household)
    public bool guard = true;
    public float guard_power = 0.8f;
    // 上墙的不到这么多人就不单独记一笔
    public int guard_tell = 10;
    // 带自己旗号出征的一国至多几家、至少出得起多少人；回家的路走这么多个月还没到的就地散了
    public int banner_most = 3, banner_least = 100, banner_walk = 12;
    // 伯爵军按国王眼下的兵征满了几成出人，至少这么多成
    public float banner_fill = 0.3f;

    // held 国王现有的兵，whole 各城全征能有多少
    public float BannerFill(float held, float whole) => whole < 1f ? banner_fill : Math.Max(banner_fill, Clamp(held / whole, 1f));

    public static bool Answered(int stance) => stance is Came or Bannered;

    // 各家出多少人里挑哪几家单独成军：上回的军还没散的先(掉头就是，不再另起)，再出兵多的，一样多的照编号；
    // 还在路上、这回不来的也占名额
    public List<long> Banners(IReadOnlyCollection<KeyValuePair<long, float>> houses, ICollection<long> afield) => houses
        .Where(house => house.Value >= banner_least || afield.Contains(house.Key))
        .OrderByDescending(house => afield.Contains(house.Key)).ThenByDescending(house => house.Value).ThenBy(house => house.Key)
        .Take(Math.Max(0, banner_most - afield.Count(seat => houses.All(house => house.Key != seat)))).Select(house => house.Key).ToList();

    // 伯爵军还该不该在外：在营、留营，或有人打上门
    public static bool Afield(int phase, int stance, bool threat) => stance == Bannered && (phase is Serving or Staying || phase == Home && threat);

    public float RefuseChance(float power, float privateShare, float control) => power >= RoyalPowerRules.Firm ? 0f
        : Clamp((refuse_power - power) / 100f + privateShare * refuse_private + (1f - Clamp(control, 1f)) * refuse_far, refuse_most);

    // rollRefuse、rollPay 都是 0~1 的随机数
    public int Stance(float power, float privateShare, float control, bool contract, bool affords, float rollRefuse, float rollPay) =>
        rollRefuse < RefuseChance(power, privateShare, control) ? Refused
        : contract && affords && power >= pay_power && rollPay < pay_chance ? Paid : Came;

    public int Term(int phase, bool cause) => (int)Math.Round((phase == Staying ? stay_months : phase == Serving ? serve_months : 0) * (cause ? cause_factor : 1f));

    // 这个月过完到哪一步。months 是这一步过了几个月(在营的只数打着仗的月份)；canStay：立了契约又付得起饷。返回 None = 重新征召
    public int Next(int phase, int months, bool cause, bool canStay) => phase switch
    {
        Serving => months < Term(Serving, cause) ? Serving : canStay ? Staying : Home,
        Staying => canStay && months < Term(Staying, cause) ? Staying : Home,
        Home => months < rest_months ? Home : None,
        _ => None
    };

    // 国王从这家还征得到几成兵。seat 都城；follower 随宗主出征的附庸国；threat 有人打上门来，守土不限期
    public float Levy(int phase, int stance, bool seat, bool follower, bool threat)
    {
        if (phase == None || threat) return 1f;
        if (seat) return follower && phase == Home ? crown_keep : 1f;
        return stance == Came && phase != Home ? 1f : 0f;
    }

    // 守城折了 loss 成以后，私兵占比还剩多少
    public float GuardLeft(float share, float loss) => share * (1f - Clamp(loss, 1f));

    private static float Clamp(float value, float most) => Math.Max(0f, Math.Min(most, value));

    public const string FileName = "FeudalServiceRules.json";
    private static FeudalServiceRules _config;

    public static FeudalServiceRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<FeudalServiceRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][服役] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new FeudalServiceRules();
        }
    }
}
