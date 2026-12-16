using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 霸府时局的数值与判定(根目录 HegemonRules.json，流程见 HegemonCourt)。算法只认数，不碰世界对象。
// 国力都按「一方势力」算：一镇连同它兼领的各镇
public sealed class HegemonRules
{
    public bool enabled = true;
    // 有几家能做军府才成局；不等土崩瓦解、自然演变成局：世袭军府占成员几成、国力合计是朝廷几倍、正统低于多少
    public int min_lords = 3;
    public float drift_share = 0.5f, drift_power = 1.5f;
    public int drift_legitimacy = 40;
    // 无人挟制天子时入京：国力至少是朝廷的几倍、每年的机会
    public float enter_power = 1.2f, enter_chance = 0.5f;
    // 争奉天子：国力至少是当权者几成、每年的机会；当权者掌朝头几年没人来争
    public float contest_ratio = 0.8f, contest_chance = 0.2f;
    public int contest_grace_years = 3;
    // 天子出奔：另一方是当权者几倍、每年的机会
    public float flee_ratio = 1.8f, flee_chance = 0.25f;
    // 诸镇火并
    public float feud_chance = 0.25f;
    public int feuds_per_year = 4;
    // 奉诏讨伐：每年的机会、要比对方强几倍；弱到几成的亲附者随征
    public float edict_chance = 0.6f, edict_ratio = 1.2f, follow_ratio = 0.5f;
    // 弱到几成的邻镇望风归附、每年的机会
    public float submit_ratio = 0.25f, submit_chance = 0.35f;
    // 不奉诏的强镇出兵相救：至少是当权者几成、机会
    public float defy_ratio = 0.6f, defy_chance = 0.35f;
    public int reward_renown = 30;
    // 自领邻镇：对方弱到几成、每年的机会、一人至多几镇
    public float adopt_ratio = 0.45f, adopt_chance = 0.15f;
    public int area_max_members = 6;
    // 掌朝几年封国公、几年加九锡
    public int duke_years = 6, king_years = 14;
    // 受禅：占天下几成(且再无别镇)、每年的机会
    public float unified_share = 0.9f, accept_chance = 0.5f;
    // 没统一就称帝的：智谋不过多少、掌朝满几年、每年的机会
    public int dull_intelligence = 3, rash_years = 5;
    public float rash_chance = 0.15f;
    // 拥立前朝幼主的一方至少是篡位者几成；别镇不到它几成的才肯归附、机会
    public float patron_ratio = 0.25f, attach_ratio = 0.8f, attach_chance = 0.7f;
    // 还没篡位时另立宗室：至少是当权者几成、每年的机会、掌朝头几年不另立
    public float rival_ratio = 0.7f, rival_chance = 0.03f;
    public int rival_grace_years = 4;
    // 给亲附的镇封国公：每年的机会
    public float ennoble_chance = 0.2f;
    // 明君谋诛权臣：每年的机会、成事的机会；无人挟制时收回一镇的机会
    public float plot_chance = 0.04f, plot_success = 0.35f, reclaim_chance = 0.4f;

    // 专权、封国公、加九锡封王(同 Empire.PowerfulMinisterStage* 的 1、2、3)
    public const int StageDominant = 1, StageDuke = 2, StageKing = 3;

    public bool Drifts(int lords, int members, double lordPower, double corePower, int legitimacy) =>
        enabled && lords >= min_lords && lords >= members * drift_share && lordPower >= corePower * drift_power &&
        legitimacy < drift_legitimacy;

    public bool MayEnter(double power, double corePower) => power >= corePower * enter_power;

    public bool MayContest(double power, double holder, int years) => years >= contest_grace_years && power >= holder * contest_ratio;

    public bool MayFlee(double power, double holder) => power >= holder * flee_ratio;

    public bool Submits(double power, double holder) => power < holder * submit_ratio;

    public bool Follows(double power, double holder) => power < holder * follow_ratio;

    public bool Defies(double power, double holder) => power >= holder * defy_ratio;

    // 一年至多升一级
    public int Stage(int current, int years)
    {
        int due = years >= king_years ? StageKing : years >= duke_years ? StageDuke : StageDominant;
        return Math.Max(current, Math.Min(due, Math.Max(StageDominant, current + 1)));
    }

    public enum Throne { Wait, Accept, Rash }

    // 称不称帝：天下归一(再无别镇、占天下九成或别无他国)且加过九锡才受禅；没统一时只有智谋短浅的忍不住
    public Throne WantsThrone(int rivals, float share, bool alone, int stage, int intelligence, int years) =>
        rivals == 0 && (share >= unified_share || alone)
            ? stage >= StageKing ? Throne.Accept : Throne.Wait
            : intelligence <= dull_intelligence && years >= rash_years ? Throne.Rash : Throne.Wait;

    public const string FileName = "HegemonRules.json";
    private static HegemonRules _config;

    public static HegemonRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<HegemonRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][霸府] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new HegemonRules();
        }
    }
}
