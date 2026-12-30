using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 修道院与大学(根目录 AbbeyRules.json)：什么时候建、垦荒藏书添多少、免多少税、几时被没收，大学出多少人。只认数，不碰世界对象；用在哪里见 AbbeySystem
public sealed class AbbeyRules
{
    public bool enabled = true;
    // 头一回铺开每城几成机会有一座，其中几成是大修道院；往后每年每城几成机会新建；花多少；几年后每年几成机会扩建成大的
    public float seed_chance = 0.12f, seed_great = 0.3f, found_chance = 0.02f, grow_chance = 0.06f;
    public int cost = 60, grow_cost = 160, grow_years = 20;
    // 垦荒：本城收成多几成；占的地免税：本城税少几成(大的加倍)；藏书：大修道院按占全文化的城几成算，研究点多几成
    public float harvest = 0.08f, tax_exempt = 0.06f, book_research = 0.15f;
    // 没收：王权到多少、每年几成机会、国王得多少钱、教廷权威减多少；改了新教的不看王权、国库，每年几成机会解散；遭劫后几个月里不顶用
    public float seize_power = 70f, seize_chance = 0.015f, reformed_chance = 0.25f, authority_loss = 3f;
    public int seize_gain = 90, plunder_months = 24;
    // 大学：受过特许的城，几口人以上、每年几成机会、花多少，一国至多几所(每几座城一所)
    public int school_people = 8000, school_cost = 260, school_most = 3, school_cities = 8;
    public float school_chance = 0.1f, school_research = 0.8f;
    // 每年几成机会出一位学者(才智在这两档之间)，候补做官；城里人守旧教的惯性只剩几成
    public float graduate_chance = 0.35f, doubt = 0.6f;
    public int graduate_least = 14, graduate_most = 24;

    public float Harvest(bool abbey, bool great) => abbey ? 1f + harvest * (great ? 2f : 1f) : 1f;
    public float Tax(bool abbey, bool great) => abbey ? 1f - Math.Min(0.5f, tax_exempt * (great ? 2f : 1f)) : 1f;
    // 全文化研究点另加几成：看有大修道院、有大学的城各占几成
    public float Research(int abbeys, int schools, int cities) =>
        cities <= 0 ? 0f : book_research * Math.Min(1f, abbeys / (float)cities) + school_research * Math.Min(1f, schools / (float)cities);
    public bool Seizes(float power, int treasury, float roll) => power >= seize_power && treasury < seize_gain * 4 && roll < seize_chance;
    public bool Dissolves(bool reformed, float roll) => reformed && roll < reformed_chance;
    public int Schools(int cities) => Math.Min(school_most, cities / Math.Max(1, school_cities) + 1);
    public bool Opens(bool charter, int people, int have, int cities, float roll) =>
        charter && people >= school_people && have < Schools(cities) && roll < school_chance;

    public const string FileName = "AbbeyRules.json";
    private static AbbeyRules _config;

    public static AbbeyRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<AbbeyRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][修道院] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new AbbeyRules();
        }
    }
}
