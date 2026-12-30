using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 婚姻无效与私生子的规则(根目录 WedlockRules.json)。只认数，不碰世界对象；用在哪里见 WedlockSystem
public sealed class WedlockRules
{
    public bool enabled = true;
    // 君主每年几成机会添一个私生子，荒淫之君翻几倍；几岁到几岁；在世的至多几个
    public float affair_chance = 0.04f, affair_vice = 2.5f;
    public int affair_from = 18, affair_until = 55, affair_most = 3;
    // 正室到了几岁还没有儿子，君主又不过几岁，才求判婚姻无效；一无所出、只有女儿的每年几成机会开口
    public int wife_age = 34, ruler_until = 58;
    public float ask_childless = 0.1f, ask_daughters = 0.03f;
    // 判了不准，隔几年再求；递上去几年后下判
    public int retry_years = 6, verdict_years = 1;
    // 教廷准不准：底子；本国教会自己判的几成准；近亲成婚加几成；教廷对本国每一点好感加几成；教权过半后每一点扣几成
    public float grant_base = 0.5f, own_church = 0.85f, kin_bonus = 0.25f, opinion_weight = 0.004f, authority_weight = 0.003f;
    // 娘家比本国强、娘家握着教廷、谢仪凑不足，各扣几成；谢仪占岁入几成
    public float strong_in_laws = 0.25f, in_laws_hold_see = 0.6f, unpaid = 0.2f, gift_share = 0.12f;
    // 不准而宗教改革已成气候的，几成机会索性与教廷决裂；娘家记恨几年、好感扣多少
    public float defy_chance = 0.35f;
    public int grievance_years = 20, grievance_opinion = -50;
    // 准正：君主过几岁仍没有嫡出子女，每年几成机会替私生子求；底子几成准；谢仪占岁入几成
    public int legit_age = 45;
    public float legit_ask = 0.08f, legit_base = 0.45f, legit_gift = 0.06f;

    public bool Strays(int age, int living, bool vice, float roll) =>
        age >= affair_from && age <= affair_until && living < affair_most && roll < affair_chance * (vice ? affair_vice : 1f);

    // 有没有由头：正室年长、没有儿子，自己还来得及再娶
    public bool Grounds(int wife, int ruler, int sons) => sons == 0 && wife >= wife_age && ruler <= ruler_until;
    public bool Asks(bool daughters, float roll) => roll < (daughters ? ask_daughters : ask_childless);
    public bool AsksLegit(int ruler, float roll) => ruler >= legit_age && roll < legit_ask;

    // 几成准。ownChurch：没有教廷管着、由本国教会自己判
    public float Odds(bool legit, bool ownChurch, bool kin, float opinion, float authority, bool strongInLaws, bool inLawsHoldSee, bool paid)
    {
        if (ownChurch) return own_church;
        float odds = (legit ? legit_base : grant_base) + opinion * opinion_weight - Math.Max(0f, authority - 50f) * authority_weight - (paid ? 0f : unpaid);
        if (!legit) odds += (kin ? kin_bonus : 0f) - (strongInLaws ? strong_in_laws : 0f) - (inLawsHoldSee ? in_laws_hold_see : 0f);
        return Math.Min(0.95f, Math.Max(0f, odds));
    }

    public const string FileName = "WedlockRules.json";
    private static WedlockRules _config;

    public static WedlockRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<WedlockRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][婚姻] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new WedlockRules();
        }
    }
}
