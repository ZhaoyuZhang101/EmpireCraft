using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 种姓的算术(根目录 CasteRules.json)，只认数，不碰世界对象。用在 CasteSystem
public sealed class CasteRules
{
    // 四等、四等之外自成一群的(奉外教的)、还没编入的外人
    public const int Priest = 0, Warrior = 1, Commoner = 2, Servant = 3, Apart = 4, Outsider = 5;

    public bool enabled = true;
    // 没立种姓制度时规矩有多严(立了为 1)；废除以后几十年才淡尽
    public float loose = 0.5f, fade_years = 40f;
    // 本地王族的出身：祭司、武士、农商、仆役各占多少
    public float[] births = { 0.12f, 0.6f, 0.18f, 0.1f };

    // 外族：据有这个文明几城或几成才算当政；治满几年编入；失势几年后留下的人归入下等，此前至少当政过几年
    public int settle_cities = 2;
    public float settle_share = 0.05f;
    public int settle_years = 45, fallen_years = 15, fallen_ruled = 15;
    // 当政没几年就走了的，这么多年内再来还接着算，过了就忘了
    public int forget_years = 40;
    // 当政的外族认可到这里才编成武士种姓；拖过 unrecognised_years 仍不被认的，自成一群
    public float settle_favor = 40f;
    public int unrecognised_years = 75;
    // 外族久居渐渐随俗：每当政一年认可多几点、至多多少；同本地王族联姻、君主大布施，每回再添多少、至多多少
    public float favor_settled = 0.4f, favor_settled_most = 24f, favor_bond = 6f, favor_bond_most = 12f;
    // 失势的外族，当政过这么久的归农商，短的归仆役
    public int fallen_commoner = 30;

    // 婆罗门认可该到多少：按王族等第，奉本土法教加、奉外教减；布施再加；每年走几点
    public float[] favor_base = { 70f, 75f, 48f, 36f, 25f, 18f };
    public float favor_home = 10f, favor_foreign = 20f, favor_gift = 18f, favor_step = 1.5f;
    // 布施：认可不到多少才施、每年拿国库几成、至少多少
    public float gift_below = 72f, gift_share = 0.03f;
    public int gift_least = 30;
    // 大布施(王位页的按钮)：花一年收入的几成、至少多少，当场添多少认可，隔几年才能再办
    public float endow_income = 0.4f, endow_favor = 15f;
    public int endow_least = 100, endow_years = 10;
    // 本土以外的印度化诸国(东南亚，见 CasteSystem.Outer)：种姓只有本土几成严，不受诸邦分裂那一套管
    public float outer = 0.3f;
    // 受认可够久的低等王族改称上一等：仆役、农商各要多少认可，每年的机会
    public float rise_servant = 58f, rise_commoner = 66f, rise_chance = 0.08f;
    // 帝国正统随认可增减，安定度随认可增减
    public float mandate_scale = 0.2f, mandate_most = 8f, favor_stability = 0.12f;

    // 分裂：据有这个文明几成、几城以上才散；每年机会的底数、认可与正统不足各添多少、皇室与地方不同等再添、至多
    public float split_share = 0.3f, split_most = 0.3f;
    public int split_cities = 6, split_gap_years = 3;
    public float split_base = 0.03f, split_size = 0.12f, split_favor = 0.0025f, split_mandate = 0.0025f, split_caste = 0.03f;
    // 一次放归地方的至多占直辖几成；正统低于这里成员国举兵自立；外族王朝散了，地方由其种姓的家族立国的机会
    public float release_share = 0.34f, war_mandate = 40f, heir_house = 0.5f;
    // 统一后的开国气象只有几年
    public int grace_years = 10;

    // 外族来攻，守军战力少几成(随规矩松严)
    // 诸邦互伐：对方至少几城才留其社稷；收不成归附的，几城以上割地，不到的赔款
    public int spare_cities = 2, spare_cede = 3;
    // 一家合到几成就到头：起码这么多，婆罗门全认可的再多 hold_favor，雄主在位再多 hold_hero
    public float hold_share = 0.2f, hold_favor = 0.3f, hold_hero = 0.12f;
    // 外族、奉外教的王朝凭兵马合到几成；都城在外、遥领这里的只守得住几成
    public float hold_force = 0.7f, hold_away = 0.35f;
    // 过了头的，每年散邦的机会另加多少
    public float split_over = 0.45f;
    // 开国雄主：同时几场、每年几成机会起兵
    public int founder_wars = 1;
    public float founder_chance = 0.35f;
    // 雄主在位，散邦的机会打几折
    public float hero_hold = 0.35f;
    public float invaded = 0.25f;
    // 据地不到几成的邦，在外族眼里常年有几分空子(0~1，见 WarOpening)
    public float invite = 0.6f, invite_share = 0.6f;

    // 官职先尽上等的机会；阶层流动、研究、作坊各少几成
    public float office = 0.8f, drift = 0.6f, research = 0.1f, output = 0.08f;
    // 议婚：同等加分、每差一等扣分；跨等成婚，每差一等上等一方损多少名望、认可
    public float marry_same = 1f, marry_gap = 0.8f, marry_favor = 4f;
    public int marry_renown = 40;

    // 平时的安定；怨气该有多少(仆役、农商占比、苛政、君主不被认可)；教团分走多少怨气；每年走几点
    public float calm = 4f, anger_servant = 80f, anger_commoner = 12f, anger_burden = 0.35f, anger_favor = 0.3f, anger_relief = 40f, anger_step = 4f;
    public float unrest_from = 40f, unrest = 0.5f;
    // 反种姓教团：怨气过线就长，平时慢慢消；城里种姓随之松几成；到 convert_at 众人改宗
    public float sect_from = 42f, sect_grow = 0.0012f, sect_fade = 0.004f, sect_loosen = 0.6f, convert_at = 0.6f, convert_left = 0.25f, convert_calm = 25f;
    public float rise_at = 65f, riot_chance = 0.12f, riot_fervor = 0.3f, riot_left = 30f;

    private static float Clamp(float value, float low, float high) => Math.Max(low, Math.Min(high, value));
    private static float Step(float now, float to, float step) => now < to ? Math.Min(to, now + step) : Math.Max(to, now - step);
    private static float At(float[] list, int index) => list == null || list.Length == 0 ? 0f : list[Math.Max(0, Math.Min(list.Length - 1, index))];

    // years：废除了几年，没废除为负
    public float Strict(bool order, float years, float before) =>
        years < 0f ? order ? 1f : loose : before * Clamp(1f - years / Math.Max(1f, fade_years), 0f, 1f);

    // 本地宗族生来属哪一等：同一家永远一样
    public int Birth(long house)
    {
        ulong hash = (ulong)house * 0x9E3779B97F4A7C15UL;
        hash ^= hash >> 29;
        hash *= 0xBF58476D1CE4E5B9UL;
        hash ^= hash >> 32;
        float total = 0f;
        foreach (float share in births) total += share;
        float roll = hash % 10000UL / 10000f * total;
        for (int rank = 0; rank < births.Length; rank++)
        {
            if (roll < births[rank]) return rank;
            roll -= births[rank];
        }
        return Warrior;
    }

    // 母家低于父家，子女降一等(至多到仆役)；上不封顶的只看父家
    public static int Child(int father, int mother) =>
        father < Servant && mother <= Servant && mother > father ? father + 1 : father;

    public bool Ruling(int held, int cities) => cities > 0 && (held >= settle_cities || held >= cities * settle_share && held > 0);

    // 外族该不该编入、编成哪一等；-1 还不到时候
    public int Settle(int ruled, int gone, int foreignFaith, float favor)
    {
        bool apart = foreignFaith * 2 > ruled;
        if (gone > 0)
        {
            if (gone < fallen_years || ruled < fallen_ruled) return -1;
            return apart ? Apart : ruled >= fallen_commoner ? Commoner : Servant;
        }
        if (ruled < settle_years) return -1;
        if (apart) return Apart;
        return favor >= settle_favor ? Warrior : ruled >= unrecognised_years ? Apart : -1;
    }

    // 当政没多久就走了的，过些年就没人记得
    public bool Forgotten(int ruled, int gone) => gone >= forget_years && ruled < fallen_ruled;

    public float FavorTarget(int rank, bool home, bool foreign, bool gift) =>
        Clamp(At(favor_base, rank) + (home ? favor_home : 0f) - (foreign ? favor_foreign : 0f) + (gift ? favor_gift : 0f), 0f, 100f);

    // 还没编入的外族，随俗了几分
    public float Settled(int ruled, int bonds) =>
        Math.Min(favor_settled_most, favor_settled * Math.Max(0, ruled)) + Math.Min(favor_bond_most, favor_bond * Math.Max(0, bonds));

    public int EndowCost(long income) => (int)Math.Max(endow_least, Math.Min(int.MaxValue, income * endow_income));

    public float Favor(float favor, float target) => favor < 0f ? target : Step(favor, target, favor_step);

    public int Rise(int rank, float favor, float roll) =>
        roll < rise_chance && (rank == Servant && favor >= rise_servant || rank == Commoner && favor >= rise_commoner) ? rank - 1 : rank;

    public int Mandate(float favor, float strict) =>
        favor < 0f ? 0 : (int)Math.Round(Clamp((favor - 50f) * mandate_scale, -mandate_most, mandate_most) * strict);

    public float SplitChance(float share, int cities, float favor, float mandate, bool otherCaste, float strict)
    {
        if (share < split_share || cities < split_cities) return 0f;
        float chance = split_base + split_size * (share - split_share) / Math.Max(0.01f, 1f - split_share) +
                       split_favor * Math.Max(0f, 60f - favor) + split_mandate * Math.Max(0f, 60f - mandate) + (otherCaste ? split_caste : 0f);
        return Math.Min(split_most, chance) * strict;
    }

    // 战胜的王族留不留对方社稷：两家都编进了种姓，对方武士以上，或两家同一个种姓
    public bool Spares(int ours, int theirs, bool sameCaste, int cities) =>
        cities >= spare_cities && ours < Outsider && theirs < Outsider && (theirs <= Warrior || sameCaste);

    // 一家撑得起这个文明的几成
    public float HoldShare(float favor, bool hero) => hold_share + hold_favor * Clamp(favor / 100f, 0f, 1f) + (hero ? hold_hero : 0f);

    public float InvadedFactor(float strict) => 1f - invaded * strict;

    // 差几等：四等之外的、外人都算低仆役一等
    public static int Gap(int a, int b) => Math.Abs(Math.Min(Apart, a) - Math.Min(Apart, b));
    public float MarryScore(int gap, float strict) => (gap == 0 ? marry_same : -marry_gap * gap) * strict;

    public float AngerTarget(float servants, float commoners, float strict, float burden, float favor, float sect) =>
        Clamp((anger_servant * servants + anger_commoner * commoners + anger_favor * Math.Max(0f, 45f - favor)) * strict + anger_burden * burden * strict - anger_relief * sect, 0f, 100f);

    public float Anger(float anger, float target) => Step(anger, target, anger_step);
    public float Sect(float sect, float anger) => Clamp(anger > sect_from ? sect + (anger - sect_from) * sect_grow : sect - sect_fade, 0f, 1f);
    public float CityStrict(float strict, float sect) => strict * (1f - sect_loosen * sect);

    public float Stability(float strict, float anger, float favor) =>
        strict * (calm + Clamp((favor - 45f) * favor_stability, -6f, 3f)) - Math.Max(0f, anger - unrest_from) * unrest;

    public static int Grade(float anger) => anger >= 60f ? 2 : anger >= 40f ? 1 : 0;

    public const string FileName = "CasteRules.json";
    private static CasteRules _config;

    public static CasteRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<CasteRules>(File.ReadAllText(path), new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace });
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][种姓] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new CasteRules();
        }
    }
}
