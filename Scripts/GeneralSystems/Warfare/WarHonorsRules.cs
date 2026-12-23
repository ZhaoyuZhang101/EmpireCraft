using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 大军主将、论功行赏、败将问责的数值与算法(根目录 WarHonorsRules.json)。算法只认数，不碰世界对象；用在哪里见 HostCommand、WarHonors
public sealed class WarHonorsRules
{
    // 主将给所统各军的战力：兵略每点加多少，至多加多少；挑主将时名将、国柱另加几分
    public float marshal_per = 0.005f, marshal_most = 0.12f, talent_fine = 3f, talent_pillar = 6f;
    // 打赢一仗的功、拿下一城的功；以少胜多至多乘几倍；兵少的一支至少分几成
    public float win = 8f, city = 14f, underdog_most = 2.5f, share_least = 0.15f;
    // 部将之功，大军主将、全国统帅各另记几成(过也一样)
    public float marshal_share = 0.6f, supreme_share = 0.3f;
    // 仗打赢了统帅另记的功(打输了记同样多的过)，兵数每满 victory_men 加一份(半份到三份)；议和收场的功按几成算
    public float victory = 12f, victory_men = 20000f, peace = 0.6f;
    // 功到多少算首功、次功、三等；首功至多几人(立功的每多 first_per 人添一个)、次功至多几人，挤不进的降一等
    public float first = 45f, second = 20f, third = 6f;
    public int first_most = 2, first_per = 6, second_most = 4;
    // 赏银：国库里能动用的至多拿出几成；每点功几两，三等各乘几倍
    public float purse = 0.12f, gold_per = 4f;
    public float[] gold_grade = { 3f, 1.8f, 1f };
    public float renown_per = 1.5f, renown_most = 200f;
    // 三等各升几级品秩
    public int[] ranks = { 3, 2, 1 };
    // 赏银发到该发的几成以下算赏薄。赏足的军长忠诚、组织度、老兵；赏薄的掉忠诚(边镇统领涨跋扈)
    public float short_from = 0.4f, loyal = 12f, org = 15f, veteran = 6f, sulk = 15f;
    // 功抵过几成；打输了的仗过加重几倍
    public float forgive = 0.7f, defeat = 1.3f;
    // 过到多少：降级罚俸、夺职、下狱、处死
    public float[] guilt = { 7f, 18f, 36f, 60f };
    // 寻常君主准戴罪立功的机会；罚俸罚几成家财；降几级；夺职几年不用；关几年；野心大的带兵将领畏罪起兵的机会
    public float pardon = 0.3f, fine_share = 0.5f;
    public int demote = 2, bar_years = 10, jail_years = 5;
    public float flee = 0.35f;

    public const int None = 0, First = 1, Second = 2, Third = 3;
    public const int Demoted = 1, Dismissed = 2, Jailed = 3, Executed = 4;

    public float Marshal(int warfare) => 1f + Math.Min(marshal_most, Math.Max(0, warfare) * marshal_per);

    // 一仗总共多少功(过也按它算，以多败少的过更大)：own、foe 是得胜一方与败方的战力
    public float Merit(float own, float foe, bool captured) =>
        win * Math.Max(1f, Math.Min(underdog_most, foe / Math.Max(1f, own))) + (captured ? city : 0f);

    public float Fault(float own, float foe, bool lost) =>
        win * Math.Max(0.5f, Math.Min(underdog_most, own / Math.Max(1f, foe))) + (lost ? city : 0f);

    public float Share(float corps, float all) => Math.Max(share_least, all <= 0f ? 0f : Math.Min(1f, corps / all));

    public float Victory(float host) => victory * Math.Max(0.5f, Math.Min(3f, host / Math.Max(1f, victory_men)));

    // 记功几等。place 按功从高到低排第几(0 起)，count 立功的共几人
    public int Grade(float merit, int place, int count)
    {
        int firsts = first_most + count / Math.Max(1, first_per);
        if (merit >= first && place < firsts) return First;
        if (merit >= second && place < firsts + second_most) return Second;
        return merit >= third ? Third : None;
    }

    public float Gold(float merit, int grade) => grade is < First or > Third ? 0f : merit * gold_per * gold_grade[grade - 1];

    // 赏银发得出几成：available 国库能动用的
    public float Funded(float owed, float available) => owed <= 0f ? 1f : Math.Max(0f, Math.Min(1f, available * purse / owed));

    public int Renown(float merit) => (int)Math.Round(Math.Min(renown_most, merit * renown_per));

    // 净过：won 这场仗打赢没有(1 赢、0 议和、-1 输)；guilt 上回准他戴罪立功时记着的
    public float Net(float fault, float merit, int won, float carried) =>
        Math.Max(0f, fault * (won < 0 ? defeat : won > 0 ? 0.5f : 1f) - merit * forgive) + (won > 0 ? 0f : carried);

    // 问什么罪。harsh 君主严苛几倍
    public int Sentence(float net, float harsh)
    {
        float weight = net * harsh;
        for (int i = guilt.Length - 1; i >= 0; i--)
            if (weight >= guilt[i]) return i + 1;
        return None;
    }

    public const string FileName = "WarHonorsRules.json";
    private static WarHonorsRules _config;

    public static WarHonorsRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<WarHonorsRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][论功] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new WarHonorsRules();
        }
    }
}
