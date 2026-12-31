using System;
using System.IO;
using EmpireCraft.Scripts.Data;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 市镇行会的规则(根目录 GuildRules.json)。只认数，不碰世界对象；用在哪里见 GuildSystem
public sealed class GuildRules
{
    public bool enabled = true;
    // 过了哪个时代行会就散了
    public int until_era = 8;
    // 商人行会该占几分：五十起，港口、商盟往上加，每座作坊往下减(至多减 workshop_most)；每年挪几分、上下几分的运气
    public float port = 14f, league = 14f, workshop = 4f, workshop_most = 26f, drift = 3f, noise = 4f;
    // 占到几分就去夺市政、每年几成机会夺成、花掉民间几成现钱
    public float take = 62f, take_chance = 0.5f, take_cost = 0.05f;
    // 学徒的怨气：手艺行会主政(师傅把持)、商人主政、一家独大各加几分；到几分闹事、几成机会；几成肯让步、让步花几成现钱
    public float unrest_craft = 5f, unrest_merchant = 3f, unrest_house = 1f, riot_at = 60f, riot_chance = 0.3f, yield = 0.5f, yield_cost = 0.08f;
    // 让步、弹压各消几分；让步后主政的一边丢几分；怨气满时城里稳定减几分；每分怨气把份额往另一方推几分
    public float yield_calm = 50f, crush_calm = 25f, yield_shift = 9f, stability = 4f, sway = 0.45f;
    // 手艺行会主政：作坊多出货，科技按这样的城占几成减；商人主政：商路多赚
    public float craft_output = 1.06f, craft_research = 0.06f, trade = 1.08f;
    // 一家坐大：城主有几两才算富；富的每年加几分、养着名家再加几分、不富的退几分；几分握住市镇；每年被赶走的机会、怨气满时再加
    public long house_money = 300;
    // 商人主政时，市面上的钱几分算在城主家名下
    public float house_share = 0.1f;
    public float house_rich = 5f, house_patron = 3f, house_fade = 4f, house_at = 60f, expel = 0.03f, expel_unrest = 0.12f;

    private static float Clamp(float value) => Math.Max(0f, Math.Min(100f, value));

    public float Target(bool isPort, bool inLeague, int workshops) =>
        Clamp(50f + (isPort ? port : 0f) + (inLeague ? league : 0f) - Math.Min(workshop_most, Math.Max(0, workshops) * workshop));

    // 怨气越重，越往不在位的那一方倒
    public float Sway(float target, int council, float unrest) =>
        Clamp(target + (council == GuildState.Merchants ? -1f : council == GuildState.Crafts ? 1f : 0f) * sway * Clamp(unrest));

    // luck 0～1
    public float Drift(float now, float target, float luck) => Clamp(now + Math.Max(-drift, Math.Min(drift, target - now)) + (luck * 2f - 1f) * noise);

    // 这几分该由哪一边主政；两边都不够就照旧
    public int Council(float merchants, int now) => merchants >= take ? GuildState.Merchants : merchants <= 100f - take ? GuildState.Crafts : now;

    public float Unrest(float now, int council, bool ruled) => Clamp(now + (ruled ? unrest_house : council == GuildState.Crafts ? unrest_craft : unrest_merchant));
    public float Hold(float now, long money, bool patron) => Clamp(now + (money >= house_money ? house_rich + (patron ? house_patron : 0f) : -house_fade));
    public float Expel(float unrest) => expel + expel_unrest * Clamp(unrest) / 100f;

    public const string FileName = "GuildRules.json";
    private static GuildRules _config;

    public static GuildRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<GuildRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][行会] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new GuildRules();
        }
    }
}
